using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;

namespace ChessMaster.GameServer
{
    /// <summary>Transportneutraler Kanal zu einem Client. Send und Close duerfen nicht blockieren.</summary>
    public interface IClientChannel
    {
        void Send(string json);
        void Close(string reason);
    }

    /// <summary>Anbindung an Identitaet, Matchmaking und Speicherung. Alle Aufrufe erfolgen ausserhalb zeitkritischer Pfade.</summary>
    public interface IHubBackend
    {
        /// <summary>Liefert null, wenn die Anmeldung abgelehnt wird.</summary>
        Task<PlayerInfo> AuthenticateAsync(Hello hello);
        /// <summary>Wertungszahl des Spielers fuer diese Bedenkzeit, 0 = ohne Wertung. Wird unter der Hub-Sperre aufgerufen.</summary>
        int RatingOf(PlayerInfo player, TimeControl tc);
        bool SupportsQueue { get; }
        void QueueJoin(PlayerInfo player, TimeControl tc, bool rated);
        void QueueLeave(string playerId);
        void PresenceChanged(string playerId, bool online);
        void GameChanged(GameSession session);
        void GameFinished(GameSession session);
    }

    public sealed class HubOptions
    {
        public string ServerName = "ChessMaster";
        public SessionOptions Session = new SessionOptions();
        public int HelloTimeoutSeconds = 10;
        public int IdleTimeoutSeconds = 35;
        public int MessageBurst = 30;
        public int MessagesPerSecond = 10;
        public int InviteTimeoutSeconds = 60;
        public int RoomTimeoutSeconds = 3600;
        public int FinishedGameRetentionSeconds = 300;
        public int MaxConnections = 5000;
        /// <summary>LAN: Beitritt ohne Code zu offenen Raeumen erlauben.</summary>
        public bool AllowOpenRooms;
    }

    /// <summary>
    /// Nachrichtenlogik des Spielservers. Wird unveraendert vom Internet-Dienst und vom LAN-Host verwendet.
    /// Alle Zustandsaenderungen laufen unter einer Sperre; Zugverarbeitung ist reine Speicherarbeit im Mikrosekundenbereich.
    /// </summary>
    public sealed class GameHub
    {
        private sealed class Client
        {
            public IClientChannel Channel;
            public PlayerInfo Player;
            public bool Authenticating;
            /// <summary>Spieler, die waehrend der laufenden Anmeldung getrennt wurden.</summary>
            public List<string> KickedMeanwhile;
            public long ConnectedAt, LastSeen, TokensAt;
            public double Tokens;
            public Room Room;
            public bool Queued;
        }

        private sealed class Room { public string Code; public PlayerInfo Host; public TimeControl Tc; public string Color; public bool Private; public long Created; }
        private sealed class Invite { public string Id; public PlayerInfo From; public string To; public TimeControl Tc; public string InviteeColor; public long Created; }
        private sealed class Finished { public GameSession Session; public long At; public string RematchBy; }

        private readonly object _sync = new object();
        private readonly HubOptions _options;
        private readonly IHubBackend _backend;
        private readonly Func<long> _now;
        private readonly Dictionary<IClientChannel, Client> _clients = new Dictionary<IClientChannel, Client>();
        private readonly Dictionary<string, Client> _online = new Dictionary<string, Client>();
        private readonly Dictionary<string, GameSession> _games = new Dictionary<string, GameSession>();
        private readonly Dictionary<string, GameSession> _gameOfPlayer = new Dictionary<string, GameSession>();
        private readonly Dictionary<string, Finished> _finished = new Dictionary<string, Finished>();
        private readonly Dictionary<string, Room> _rooms = new Dictionary<string, Room>();
        private readonly Dictionary<string, Invite> _invites = new Dictionary<string, Invite>();

        /// <summary>Codealphabet ohne leicht verwechselbare Zeichen.</summary>
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public GameHub(HubOptions options, IHubBackend backend, Func<long> monotonicMilliseconds)
        {
            _options = options; _backend = backend; _now = monotonicMilliseconds;
        }

        public int ConnectionCount { get { lock (_sync) return _clients.Count; } }
        public int OnlineCount { get { lock (_sync) return _online.Count; } }
        public int ActiveGameCount { get { lock (_sync) return _games.Count; } }

        /// <summary>Meldet alle laufenden Partien erneut, damit auch die Bedenkzeit seit dem letzten Zug gesichert wird.</summary>
        public void ReportGames()
        {
            lock (_sync) foreach (var g in _games.Values) if (!g.TimeControl.Unlimited) _backend.GameChanged(g);
        }

        // ---------- Verbindungen ----------

        public bool Connect(IClientChannel channel)
        {
            lock (_sync)
            {
                if (_clients.Count >= _options.MaxConnections) return false;
                long now = _now();
                _clients[channel] = new Client { Channel = channel, ConnectedAt = now, LastSeen = now, TokensAt = now, Tokens = _options.MessageBurst };
                return true;
            }
        }

        public void Disconnect(IClientChannel channel)
        {
            lock (_sync)
            {
                Client c;
                if (!_clients.TryGetValue(channel, out c)) return;
                _clients.Remove(channel);
                if (c.Player == null) return;
                Client current;
                if (!_online.TryGetValue(c.Player.Id, out current) || current != c) return; // bereits durch neue Verbindung ersetzt
                _online.Remove(c.Player.Id);
                LeaveQueue(c);
                CloseRoom(c);
                _backend.PresenceChanged(c.Player.Id, false);
                GameSession game;
                if (_gameOfPlayer.TryGetValue(c.Player.Id, out game)) SetOnline(game, c.Player.Id, false);
            }
        }

        public void Receive(IClientChannel channel, string json)
        {
            Client c;
            Message message;
            lock (_sync)
            {
                if (!_clients.TryGetValue(channel, out c)) return;
                if (!TakeToken(c)) { Error(c, ErrorCodes.RateLimited); Drop(c, ErrorCodes.RateLimited); return; }
                if (json == null || json.Length > ProtocolInfo.MaxClientMessageBytes || !MessageCodec.TryDecode(json, out message))
                {
                    Error(c, ErrorCodes.BadMessage);
                    return;
                }
                c.LastSeen = _now();
                if (message is Ping) { Send(c, new Pong { ClientTime = ((Ping)message).ClientTime }); return; }
                if (!(message is Hello))
                {
                    if (c.Player == null) { Error(c, ErrorCodes.Unauthorized); return; }
                    Handle(c, message);
                    return;
                }
                if (c.Player != null || c.Authenticating) { Error(c, ErrorCodes.BadMessage); return; }
                if (((Hello)message).Version != ProtocolInfo.Version) { Error(c, ErrorCodes.Version); Drop(c, ErrorCodes.Version); return; }
                c.Authenticating = true;
            }
            Authenticate(c, (Hello)message);
        }

        private async void Authenticate(Client c, Hello hello)
        {
            PlayerInfo player = null;
            try { player = await _backend.AuthenticateAsync(hello).ConfigureAwait(false); }
            catch (Exception) { /* wird unten als Ablehnung behandelt */ }
            lock (_sync)
            {
                c.Authenticating = false;
                if (!_clients.ContainsKey(c.Channel)) return;
                if (player == null || (c.KickedMeanwhile != null && c.KickedMeanwhile.Contains(player.Id))) { Error(c, ErrorCodes.Unauthorized); Drop(c, ErrorCodes.Unauthorized); return; }
                Client old;
                if (_online.TryGetValue(player.Id, out old))
                {
                    Error(old, ErrorCodes.Superseded);
                    LeaveQueue(old);
                    CloseRoom(old);
                    _clients.Remove(old.Channel);
                    old.Channel.Close(ErrorCodes.Superseded);
                }
                c.Player = player;
                _online[player.Id] = c;
                _backend.PresenceChanged(player.Id, true);
                GameSession game;
                _gameOfPlayer.TryGetValue(player.Id, out game);
                Send(c, new Welcome { You = player, ServerName = _options.ServerName, ActiveGameId = game == null ? null : game.Id });
                if (game != null) { SetOnline(game, player.Id, true); SendState(c, game); }
            }
        }

        private bool TakeToken(Client c)
        {
            long now = _now();
            c.Tokens = Math.Min(_options.MessageBurst, c.Tokens + (now - c.TokensAt) / 1000.0 * _options.MessagesPerSecond);
            c.TokensAt = now;
            if (c.Tokens < 1) return false;
            c.Tokens -= 1;
            return true;
        }

        private void Drop(Client c, string reason)
        {
            Disconnect(c.Channel);
            c.Channel.Close(reason);
        }

        // ---------- Nachrichten ----------

        private void Handle(Client c, Message message)
        {
            if (message is MoveRequest) OnMove(c, (MoveRequest)message);
            else if (message is Resign) OnResign(c, (Resign)message);
            else if (message is DrawAction) OnDraw(c, (DrawAction)message);
            else if (message is SyncRequest) OnSync(c, (SyncRequest)message);
            else if (message is QueueJoin) OnQueueJoin(c, (QueueJoin)message);
            else if (message is QueueLeave) { LeaveQueue(c); Send(c, new QueueStatus { Queued = false }); }
            else if (message is RoomCreate) OnRoomCreate(c, (RoomCreate)message);
            else if (message is RoomCancel) { CloseRoom(c); Send(c, new RoomClosed()); }
            else if (message is RoomJoin) OnRoomJoin(c, (RoomJoin)message);
            else if (message is InviteSend) OnInviteSend(c, (InviteSend)message);
            else if (message is InviteReply) OnInviteReply(c, (InviteReply)message);
            else if (message is RematchRequest) OnRematch(c, (RematchRequest)message);
            else Error(c, ErrorCodes.BadMessage);
        }

        private GameSession FindGame(Client c, string gameId)
        {
            GameSession game;
            Side side;
            if (gameId != null && _games.TryGetValue(gameId, out game) && game.TryGetSide(c.Player.Id, out side)) return game;
            Finished f;
            bool over = gameId != null && _finished.TryGetValue(gameId, out f) && f.Session.TryGetSide(c.Player.Id, out side);
            Error(c, over ? ErrorCodes.GameOver : ErrorCodes.NotInGame);
            return null;
        }

        private void OnMove(Client c, MoveRequest m)
        {
            var game = FindGame(c, m.GameId);
            if (game == null) return;
            long now = _now();
            var offerBefore = game.DrawOfferBy;
            MoveRecord record;
            string error = game.Move(c.Player.Id, m.Uci, m.Ply, now, out record);
            if (error != null)
            {
                Error(c, error);
                if (game.IsOver) CompleteGame(game);
                else SendState(c, game); // Client auf den verbindlichen Stand zuruecksetzen
                return;
            }
            Broadcast(game, new MoveMade { GameId = game.Id, Uci = record.Uci, San = record.San, Ply = record.Ply, Fen = record.FenAfter, Clock = game.Clock(now) });
            if (offerBefore.HasValue && !game.DrawOfferBy.HasValue && !game.IsOver) Broadcast(game, new DrawState { GameId = game.Id, Declined = true });
            if (game.IsOver) CompleteGame(game);
            else _backend.GameChanged(game);
        }

        private void OnResign(Client c, Resign m)
        {
            var game = FindGame(c, m.GameId);
            if (game == null) return;
            string error = game.Resign(c.Player.Id, _now());
            if (error != null) Error(c, error);
            if (game.IsOver) CompleteGame(game);
        }

        private void OnDraw(Client c, DrawAction m)
        {
            var game = FindGame(c, m.GameId);
            if (game == null) return;
            string error = game.Draw(c.Player.Id, m.Action, _now());
            if (game.IsOver) { CompleteGame(game); return; }
            if (error != null) { Error(c, error); return; }
            Broadcast(game, new DrawState
            {
                GameId = game.Id,
                OfferedBy = game.DrawOfferBy.HasValue ? GameSession.Name(game.DrawOfferBy.Value) : null,
                Declined = m.Action == DrawAction.Decline
            });
        }

        private void OnSync(Client c, SyncRequest m)
        {
            Finished f;
            Side side;
            if (m.GameId != null && _finished.TryGetValue(m.GameId, out f) && f.Session.TryGetSide(c.Player.Id, out side)) { SendState(c, f.Session); return; }
            var game = FindGame(c, m.GameId);
            if (game != null) SendState(c, game);
        }

        private bool EnsureFree(Client c, TimeControl tc)
        {
            if (_gameOfPlayer.ContainsKey(c.Player.Id)) { Error(c, ErrorCodes.AlreadyPlaying); return false; }
            if (tc == null || !tc.IsValid) { Error(c, ErrorCodes.InvalidTimeControl); return false; }
            return true;
        }

        private void OnQueueJoin(Client c, QueueJoin m)
        {
            if (!_backend.SupportsQueue) { Error(c, ErrorCodes.Unsupported); return; }
            if (!EnsureFree(c, m.TimeControl)) return;
            if (m.TimeControl.Unlimited) { Error(c, ErrorCodes.InvalidTimeControl); return; }
            if (m.Rated && c.Player.IsGuest) { Error(c, ErrorCodes.RatedNeedsAccount); return; }
            CloseRoom(c);
            LeaveQueue(c);
            c.Queued = true;
            _backend.QueueJoin(c.Player, m.TimeControl, m.Rated);
            Send(c, new QueueStatus { Queued = true, TimeControl = m.TimeControl });
        }

        private void LeaveQueue(Client c)
        {
            if (!c.Queued) return;
            c.Queued = false;
            _backend.QueueLeave(c.Player.Id);
        }

        private void OnRoomCreate(Client c, RoomCreate m)
        {
            if (!EnsureFree(c, m.TimeControl)) return;
            if (!Colors.IsValidChoice(m.Color)) { Error(c, ErrorCodes.BadMessage); return; }
            LeaveQueue(c);
            CloseRoom(c);
            string code;
            do code = NewCode(6); while (_rooms.ContainsKey(code));
            var room = new Room { Code = code, Host = c.Player, Tc = m.TimeControl, Color = m.Color, Private = m.Private || !_options.AllowOpenRooms, Created = _now() };
            _rooms[code] = room;
            c.Room = room;
            Send(c, new RoomCreated { Code = code, TimeControl = room.Tc, Private = room.Private });
        }

        private void CloseRoom(Client c)
        {
            if (c.Room == null) return;
            _rooms.Remove(c.Room.Code);
            c.Room = null;
        }

        private void OnRoomJoin(Client c, RoomJoin m)
        {
            if (_gameOfPlayer.ContainsKey(c.Player.Id)) { Error(c, ErrorCodes.AlreadyPlaying); return; }
            Room room = null;
            string code = (m.Code ?? "").Trim().ToUpperInvariant();
            if (code.Length > 0) _rooms.TryGetValue(code, out room);
            else if (_options.AllowOpenRooms)
            {
                foreach (var r in _rooms.Values) if (!r.Private && r.Host.Id != c.Player.Id) { room = r; break; }
                if (room == null && _rooms.Count > 0) { Error(c, ErrorCodes.CodeRequired); return; }
            }
            Client host;
            if (room == null || room.Host.Id == c.Player.Id || !_online.TryGetValue(room.Host.Id, out host)) { Error(c, ErrorCodes.RoomNotFound); return; }
            LeaveQueue(c);
            CloseRoom(c);
            StartGame(room.Host, c.Player, room.Color, room.Tc, false);
        }

        private void OnInviteSend(Client c, InviteSend m)
        {
            if (!EnsureFree(c, m.TimeControl)) return;
            Client target;
            if (!Colors.IsValidChoice(m.Color) || m.ToPlayerId == null || m.ToPlayerId == c.Player.Id) { Error(c, ErrorCodes.BadMessage); return; }
            if (!_online.TryGetValue(m.ToPlayerId, out target) || _gameOfPlayer.ContainsKey(m.ToPlayerId)) { Error(c, ErrorCodes.PlayerOffline); return; }
            int open = 0;
            foreach (var i in _invites.Values) if (i.From.Id == c.Player.Id) open++;
            if (open >= 5) { Error(c, ErrorCodes.RateLimited); return; }
            string inviteeColor = m.Color == Colors.White ? Colors.Black : m.Color == Colors.Black ? Colors.White : Colors.Random;
            var invite = new Invite { Id = NewId(), From = c.Player, To = m.ToPlayerId, Tc = m.TimeControl, InviteeColor = inviteeColor, Created = _now() };
            _invites[invite.Id] = invite;
            Send(target, new InviteReceived { InviteId = invite.Id, From = c.Player, TimeControl = invite.Tc, Color = inviteeColor });
            Send(c, new InviteResult { InviteId = invite.Id, Status = InviteResult.Sent });
        }

        private void OnInviteReply(Client c, InviteReply m)
        {
            Invite invite;
            if (m.InviteId == null || !_invites.TryGetValue(m.InviteId, out invite) || invite.To != c.Player.Id) { Error(c, ErrorCodes.RoomNotFound); return; }
            _invites.Remove(invite.Id);
            Client host;
            bool hostReady = _online.TryGetValue(invite.From.Id, out host) && !_gameOfPlayer.ContainsKey(invite.From.Id);
            if (!m.Accept) { if (host != null) Send(host, new InviteResult { InviteId = invite.Id, Status = InviteResult.Declined }); return; }
            if (!hostReady) { Error(c, ErrorCodes.PlayerOffline); return; }
            if (_gameOfPlayer.ContainsKey(c.Player.Id)) { Error(c, ErrorCodes.AlreadyPlaying); return; }
            StartGame(c.Player, invite.From, invite.InviteeColor, invite.Tc, false);
        }

        private void OnRematch(Client c, RematchRequest m)
        {
            Finished f;
            Side side;
            if (m.GameId == null || !_finished.TryGetValue(m.GameId, out f) || !f.Session.TryGetSide(c.Player.Id, out side)) { Error(c, ErrorCodes.NotInGame); return; }
            var opponent = f.Session.Player(side.Opponent());
            Client other;
            if (!_online.TryGetValue(opponent.Id, out other) || _gameOfPlayer.ContainsKey(opponent.Id) || _gameOfPlayer.ContainsKey(c.Player.Id)) { Error(c, ErrorCodes.PlayerOffline); return; }
            if (f.RematchBy == opponent.Id)
            {
                _finished.Remove(m.GameId);
                // Farben tauschen; aktuelle Wertungszahlen aus den Verbindungen verwenden.
                StartGame(c.Player, other.Player, side == Side.White ? Colors.Black : Colors.White, f.Session.TimeControl, f.Session.Rated);
                return;
            }
            f.RematchBy = c.Player.Id;
            var state = new RematchState { GameId = m.GameId, OfferedBy = GameSession.Name(side) };
            Send(c, state);
            Send(other, state);
        }

        // ---------- Partien ----------

        /// <summary>Startet eine vom Matchmaking gebildete Paarung. False, wenn ein Spieler nicht mehr verfuegbar ist.</summary>
        public bool StartMatched(string firstId, string secondId, TimeControl tc, bool rated)
        {
            lock (_sync)
            {
                Client a, b;
                bool okA = _online.TryGetValue(firstId, out a) && a.Queued && !_gameOfPlayer.ContainsKey(firstId);
                bool okB = _online.TryGetValue(secondId, out b) && b.Queued && !_gameOfPlayer.ContainsKey(secondId);
                if (okA && okB) { a.Queued = false; b.Queued = false; StartGame(a.Player, b.Player, Colors.Random, tc, rated); return true; }
                // Den verfuegbaren Spieler wieder einreihen.
                if (okA) _backend.QueueJoin(a.Player, tc, rated);
                if (okB) _backend.QueueJoin(b.Player, tc, rated);
                return false;
            }
        }

        private void StartGame(PlayerInfo first, PlayerInfo second, string firstColor, TimeControl tc, bool rated)
        {
            foreach (string id in new[] { first.Id, second.Id })
            {
                Client c;
                if (_online.TryGetValue(id, out c)) { LeaveQueue(c); CloseRoom(c); }
            }
            bool firstWhite = firstColor == Colors.White || (firstColor == Colors.Random && RandomByte() % 2 == 0);
            first = ForGame(first, tc); second = ForGame(second, tc);
            var game = new GameSession(NewId(), firstWhite ? first : second, firstWhite ? second : first, tc, rated, _options.Session, _now());
            Register(game);
            _backend.GameChanged(game);
            foreach (var side in new[] { Side.White, Side.Black })
            {
                Client c;
                if (_online.TryGetValue(game.Player(side).Id, out c)) SendState(c, game);
            }
        }

        private PlayerInfo ForGame(PlayerInfo p, TimeControl tc)
        {
            return new PlayerInfo { Id = p.Id, Name = p.Name, IsGuest = p.IsGuest, Avatar = p.Avatar, Rating = _backend.RatingOf(p, tc) };
        }

        /// <summary>
        /// Trennt einen Spieler, etwa nach einer Sperre durch die Verwaltung. Gilt auch fuer Anmeldungen, die gerade geprueft werden:
        /// Sie koennten das Konto noch vor der Sperre gelesen haben.
        /// </summary>
        public void Kick(string playerId)
        {
            lock (_sync)
            {
                foreach (var pending in _clients.Values)
                    if (pending.Authenticating) (pending.KickedMeanwhile = pending.KickedMeanwhile ?? new List<string>()).Add(playerId);
                Client c;
                if (!_online.TryGetValue(playerId, out c)) return;
                Error(c, ErrorCodes.Unauthorized);
                Drop(c, ErrorCodes.Unauthorized);
            }
        }

        private void Register(GameSession game)
        {
            _games[game.Id] = game;
            _gameOfPlayer[game.White.Id] = game;
            _gameOfPlayer[game.Black.Id] = game;
        }

        /// <summary>Uebernimmt eine nach Serverneustart geladene Partie. Beide Spieler gelten zunaechst als getrennt.</summary>
        public void Restore(GameSession game)
        {
            lock (_sync)
            {
                if (_games.ContainsKey(game.Id) || _gameOfPlayer.ContainsKey(game.White.Id) || _gameOfPlayer.ContainsKey(game.Black.Id)) return;
                Register(game);
                long now = _now();
                game.SetOnline(game.White.Id, _online.ContainsKey(game.White.Id), now);
                game.SetOnline(game.Black.Id, _online.ContainsKey(game.Black.Id), now);
            }
        }

        private void CompleteGame(GameSession game)
        {
            if (!_games.Remove(game.Id)) return;
            _gameOfPlayer.Remove(game.White.Id);
            _gameOfPlayer.Remove(game.Black.Id);
            _finished[game.Id] = new Finished { Session = game, At = _now() };
            Broadcast(game, game.Over);
            _backend.GameFinished(game);
        }

        /// <summary>Teilt neue Wertungszahlen mit, sobald sie gespeichert sind.</summary>
        public void NotifyRating(string gameId, string playerId, int rating, int delta)
        {
            lock (_sync)
            {
                Client c;
                if (!_online.TryGetValue(playerId, out c)) return;
                Send(c, new RatingUpdate { GameId = gameId, Rating = rating, Delta = delta });
            }
        }

        private void SetOnline(GameSession game, string playerId, bool online)
        {
            game.SetOnline(playerId, online, _now());
            Side side;
            Client opponent;
            if (game.TryGetSide(playerId, out side) && _online.TryGetValue(game.Player(side.Opponent()).Id, out opponent))
                Send(opponent, new OpponentStatus { GameId = game.Id, Online = online, GraceSeconds = online ? 0 : game.GraceSeconds });
        }

        /// <summary>Regelmaessig aufrufen (etwa alle 100-250 ms): Uhren, Fristen, tote Verbindungen.</summary>
        public void Tick()
        {
            lock (_sync)
            {
                long now = _now();
                List<GameSession> ended = null;
                foreach (var g in _games.Values) if (g.Tick(now)) (ended = ended ?? new List<GameSession>()).Add(g);
                if (ended != null) foreach (var g in ended) CompleteGame(g);

                List<Client> dead = null;
                foreach (var c in _clients.Values)
                {
                    bool noHello = c.Player == null && now - c.ConnectedAt > _options.HelloTimeoutSeconds * 1000L;
                    if (noHello || now - c.LastSeen > _options.IdleTimeoutSeconds * 1000L) (dead = dead ?? new List<Client>()).Add(c);
                }
                if (dead != null) foreach (var c in dead) Drop(c, "timeout");

                List<Invite> expired = null;
                foreach (var i in _invites.Values) if (now - i.Created > _options.InviteTimeoutSeconds * 1000L) (expired = expired ?? new List<Invite>()).Add(i);
                if (expired != null)
                    foreach (var i in expired)
                    {
                        _invites.Remove(i.Id);
                        foreach (string id in new[] { i.From.Id, i.To })
                        {
                            Client c;
                            if (_online.TryGetValue(id, out c)) Send(c, new InviteResult { InviteId = i.Id, Status = InviteResult.Expired });
                        }
                    }

                List<Client> staleRooms = null;
                foreach (var c in _online.Values)
                    if (c.Room != null && now - c.Room.Created > _options.RoomTimeoutSeconds * 1000L) (staleRooms = staleRooms ?? new List<Client>()).Add(c);
                if (staleRooms != null) foreach (var c in staleRooms) { CloseRoom(c); Send(c, new RoomClosed()); }

                List<string> old = null;
                foreach (var f in _finished) if (now - f.Value.At > _options.FinishedGameRetentionSeconds * 1000L) (old = old ?? new List<string>()).Add(f.Key);
                if (old != null) foreach (string id in old) _finished.Remove(id);
            }
        }

        // ---------- Senden ----------

        private void SendState(Client c, GameSession game)
        {
            Side side;
            if (game.TryGetSide(c.Player.Id, out side)) Send(c, game.Snapshot(side, _now()));
        }

        private void Broadcast(GameSession game, Message message)
        {
            string json = MessageCodec.Encode(message);
            Client c;
            if (_online.TryGetValue(game.White.Id, out c)) c.Channel.Send(json);
            if (_online.TryGetValue(game.Black.Id, out c)) c.Channel.Send(json);
        }

        private static void Send(Client c, Message message) { c.Channel.Send(MessageCodec.Encode(message)); }
        private static void Error(Client c, string code) { Send(c, new ErrorMessage { Code = code }); }

        private static byte RandomByte() { var b = new byte[1]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b); return b[0]; }
        private static string NewId() { return Guid.NewGuid().ToString("N"); }

        private static string NewCode(int length)
        {
            var bytes = new byte[length];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = CodeAlphabet[bytes[i] % CodeAlphabet.Length];
            return new string(chars);
        }
    }
}
