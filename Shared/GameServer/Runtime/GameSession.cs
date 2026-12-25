using System;
using System.Collections.Generic;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;

namespace ChessMaster.GameServer
{
    public sealed class SessionOptions
    {
        /// <summary>Frist fuer den jeweils ersten Zug; danach wird die Partie ohne Wertung abgebrochen. 0 = aus.</summary>
        public int FirstMoveTimeoutSeconds = 60;
        /// <summary>Wiederverbindungsfrist bei Partien mit Uhr.</summary>
        public int ReconnectGraceSeconds = 60;
        /// <summary>Wiederverbindungsfrist bei Partien ohne Zeitbegrenzung.</summary>
        public int ReconnectGraceUnlimitedSeconds = 300;
    }

    /// <summary>
    /// Eine Partie mit verbindlichem Zustand: Regeln, Uhr, Remisangebote, Verbindungsfristen.
    /// Zeit wird in monotonen Millisekunden uebergeben, dadurch ist die Klasse deterministisch testbar.
    /// Nicht threadsicher; der Aufrufer serialisiert die Zugriffe.
    /// </summary>
    public sealed class GameSession
    {
        private readonly SessionOptions _options;
        private readonly long[] _remaining = new long[2];
        private readonly long[] _offlineSince = { -1, -1 };
        private long _turnStarted;

        public GameSession(string id, PlayerInfo white, PlayerInfo black, TimeControl tc, bool rated, SessionOptions options, long now,
            IEnumerable<string> moves = null, long whiteMs = -1, long blackMs = -1)
        {
            if (white == null || black == null) throw new ArgumentNullException("white");
            if (white.Id == black.Id) throw new ArgumentException("Ein Spieler kann nicht gegen sich selbst spielen.");
            Id = id; White = white; Black = black; TimeControl = tc; Rated = rated;
            _options = options;
            Game = moves == null ? new ChessGame() : ChessGame.FromUciMoves(moves);
            _remaining[0] = whiteMs >= 0 ? whiteMs : tc.BaseSeconds * 1000L;
            _remaining[1] = blackMs >= 0 ? blackMs : tc.BaseSeconds * 1000L;
            _turnStarted = now;
        }

        public string Id { get; private set; }
        public PlayerInfo White { get; private set; }
        public PlayerInfo Black { get; private set; }
        public TimeControl TimeControl { get; private set; }
        public bool Rated { get; private set; }
        public ChessGame Game { get; private set; }
        public GameOver Over { get; private set; }
        public Side? DrawOfferBy { get; private set; }
        /// <summary>Verhindert, dass ein Spieler in derselben Stellungsphase wiederholt Remis anbietet.</summary>
        private readonly int[] _lastOfferPly = { -100, -100 };

        public bool IsOver { get { return Over != null; } }
        public PlayerInfo Player(Side side) { return side == Side.White ? White : Black; }

        public bool TryGetSide(string playerId, out Side side)
        {
            side = Side.White;
            if (White.Id == playerId) return true;
            if (Black.Id == playerId) { side = Side.Black; return true; }
            return false;
        }

        /// <summary>Die Uhr laeuft ab dem ersten Zug von Weiss.</summary>
        private bool ClockRunning { get { return !TimeControl.Unlimited && !IsOver && Game.Ply >= 1; } }

        public long RemainingMs(Side side, long now)
        {
            long ms = _remaining[(int)side];
            if (ClockRunning && Game.SideToMove == side) ms -= now - _turnStarted;
            return Math.Max(0, ms);
        }

        public ClockState Clock(long now)
        {
            return new ClockState
            {
                WhiteMs = RemainingMs(Side.White, now),
                BlackMs = RemainingMs(Side.Black, now),
                Running = ClockRunning ? Name(Game.SideToMove) : null
            };
        }

        /// <summary>Prueft und spielt einen Zug. Liefert null bei Erfolg, sonst einen Fehlercode.</summary>
        public string Move(string playerId, string uci, int ply, long now, out MoveRecord record)
        {
            record = null;
            Side side;
            if (!TryGetSide(playerId, out side)) return ErrorCodes.NotInGame;
            Tick(now);
            if (IsOver) return ErrorCodes.GameOver;
            if (ply != Game.Ply) return ErrorCodes.StalePosition;
            if (Game.SideToMove != side) return ErrorCodes.NotYourTurn;

            bool clockWasRunning = ClockRunning;
            if (!Game.TryMove(uci, out record)) return ErrorCodes.IllegalMove;
            if (clockWasRunning) _remaining[(int)side] -= now - _turnStarted;
            if (!TimeControl.Unlimited) _remaining[(int)side] += TimeControl.IncrementSeconds * 1000L;
            _turnStarted = now;
            // Ein eigener Zug zieht das eigene Angebot nicht zurueck, lehnt aber das des Gegners ab.
            if (DrawOfferBy == side.Opponent()) DrawOfferBy = null;
            if (Game.IsOver) Finish(Game.Result, ReasonOf(Game.Status), now);
            return null;
        }

        public string Resign(string playerId, long now)
        {
            Side side;
            if (!TryGetSide(playerId, out side)) return ErrorCodes.NotInGame;
            Tick(now);
            if (IsOver) return ErrorCodes.GameOver;
            if (Game.Ply < 2) Finish("*", EndReasons.Aborted, now);
            else Finish(WinFor(side.Opponent()), EndReasons.Resign, now);
            return null;
        }

        public string Draw(string playerId, string action, long now)
        {
            Side side;
            if (!TryGetSide(playerId, out side)) return ErrorCodes.NotInGame;
            Tick(now);
            if (IsOver) return ErrorCodes.GameOver;
            if (action == DrawAction.Offer)
            {
                if (DrawOfferBy == side.Opponent()) { Finish("1/2-1/2", EndReasons.DrawAgreed, now); return null; }
                if (DrawOfferBy == side) return null;
                if (Game.Ply < 2 || Game.Ply - _lastOfferPly[(int)side] < 6) return ErrorCodes.RateLimited;
                _lastOfferPly[(int)side] = Game.Ply;
                DrawOfferBy = side;
                return null;
            }
            if (DrawOfferBy != side.Opponent()) return ErrorCodes.BadMessage;
            if (action == DrawAction.Accept) { Finish("1/2-1/2", EndReasons.DrawAgreed, now); return null; }
            if (action == DrawAction.Decline) { DrawOfferBy = null; return null; }
            return ErrorCodes.BadMessage;
        }

        public void SetOnline(string playerId, bool online, long now)
        {
            Side side;
            if (TryGetSide(playerId, out side))
            {
                if (online) _offlineSince[(int)side] = -1;
                else if (_offlineSince[(int)side] < 0) _offlineSince[(int)side] = now;
            }
        }

        public bool IsOnline(Side side) { return _offlineSince[(int)side] < 0; }
        public int GraceSeconds { get { return TimeControl.Unlimited ? _options.ReconnectGraceUnlimitedSeconds : _options.ReconnectGraceSeconds; } }

        /// <summary>Prueft Zeitueberschreitung, erste Zuege und abgelaufene Verbindungsfristen. True, wenn die Partie dadurch endet.</summary>
        public bool Tick(long now)
        {
            if (IsOver) return false;
            var turn = Game.SideToMove;
            if (ClockRunning && RemainingMs(turn, now) <= 0)
            {
                _remaining[(int)turn] = 0;
                if (Game.Position.CanMate(turn.Opponent())) Finish(WinFor(turn.Opponent()), EndReasons.Timeout, now);
                else Finish("1/2-1/2", EndReasons.TimeoutInsufficient, now);
                return true;
            }
            if (Game.Ply < 2 && _options.FirstMoveTimeoutSeconds > 0 && !TimeControl.Unlimited
                && now - _turnStarted >= _options.FirstMoveTimeoutSeconds * 1000L)
            {
                Finish("*", EndReasons.Aborted, now);
                return true;
            }
            for (int s = 0; s < 2; s++)
            {
                if (_offlineSince[s] < 0 || now - _offlineSince[s] < GraceSeconds * 1000L) continue;
                // Sind beide fort, gibt es keinen Sieger.
                bool bothGone = _offlineSince[1 - s] >= 0;
                if (Game.Ply < 2 || bothGone) Finish("*", EndReasons.Aborted, now);
                else Finish(WinFor((Side)(1 - s)), EndReasons.Abandoned, now);
                return true;
            }
            return false;
        }

        private void Finish(string result, string reason, long now)
        {
            if (!TimeControl.Unlimited)
            {
                _remaining[0] = RemainingMs(Side.White, now);
                _remaining[1] = RemainingMs(Side.Black, now);
            }
            DrawOfferBy = null;
            Over = new GameOver { GameId = Id, Result = result, Reason = reason };
            Over.Clock = Clock(now);
        }

        public GameState Snapshot(Side viewer, long now)
        {
            return new GameState
            {
                GameId = Id, White = White, Black = Black, TimeControl = TimeControl, Rated = Rated,
                Moves = Game.UciMoves(), Fen = Game.Fen, Clock = Clock(now),
                DrawOfferBy = DrawOfferBy.HasValue ? Name(DrawOfferBy.Value) : null,
                OpponentOnline = IsOnline(viewer.Opponent()),
                Over = Over
            };
        }

        public static string Name(Side side) { return side == Side.White ? Colors.White : Colors.Black; }
        private static string WinFor(Side side) { return side == Side.White ? "1-0" : "0-1"; }

        private static string ReasonOf(GameStatus status)
        {
            switch (status)
            {
                case GameStatus.Checkmate: return EndReasons.Checkmate;
                case GameStatus.Stalemate: return EndReasons.Stalemate;
                case GameStatus.ThreefoldRepetition: return EndReasons.Repetition;
                case GameStatus.FiftyMoveRule: return EndReasons.FiftyMoves;
                default: return EndReasons.InsufficientMaterial;
            }
        }
    }

    public static class Elo
    {
        /// <summary>K-Faktor nach FIDE-Vorbild: 40 fuer Neulinge, 20 normal, 10 ab 2400.</summary>
        public static int KFactor(int rating, int gamesPlayed) { return gamesPlayed < 30 ? 40 : rating >= 2400 ? 10 : 20; }

        public static double Expected(int rating, int opponent) { return 1.0 / (1.0 + Math.Pow(10, (opponent - rating) / 400.0)); }

        /// <param name="score">1 Sieg, 0.5 Remis, 0 Niederlage</param>
        public static int Delta(int rating, int opponent, double score, int gamesPlayed)
        {
            int delta = (int)Math.Round(KFactor(rating, gamesPlayed) * (score - Expected(rating, opponent)), MidpointRounding.AwayFromZero);
            return Math.Max(delta, 100 - rating); // Untergrenze 100
        }
    }
}
