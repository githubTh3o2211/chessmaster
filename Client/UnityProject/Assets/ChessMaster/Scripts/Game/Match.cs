using System;
using System.Collections.Generic;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;
using ChessMaster.Client.Data;
using ChessMaster.GameClient;
using ChessMaster.Protocol;
using UnityEngine;

namespace ChessMaster.Client
{
    /// <summary>Eine laufende Partie aus Sicht der Oberflaeche, unabhaengig davon, wer den Zustand verwaltet.</summary>
    public abstract class Match : IDisposable
    {
        public ChessGame Game { get; protected set; }
        public Side ViewSide { get; protected set; }
        public GameRecord Record { get; protected set; }
        public string Result { get; protected set; }
        public string Reason { get; protected set; }
        public bool IsOver { get { return Reason != null; } }

        public abstract string Name(Side side);
        public abstract bool HumanCanMove { get; }
        public abstract bool TryHumanMove(ChessMove move);
        /// <summary>Verbleibende Zeit oder -1 ohne Uhr.</summary>
        public abstract long ClockMs(Side side);
        public abstract void Resign();
        public virtual string Subtitle { get { return ""; } }
        public virtual string Status { get { return null; } }
        public virtual bool CanUndo { get { return false; } }
        public virtual bool CanHint { get { return false; } }
        public virtual bool CanPause { get { return false; } }
        public virtual bool CanOfferDraw { get { return false; } }
        public virtual bool Paused { get { return false; } set { } }
        public virtual void Undo() { }
        public virtual void Update() { }
        public virtual void Dispose() { }

        /// <summary>(Zug, sofort): Ein Zug wurde ausgefuehrt und soll dargestellt werden.</summary>
        public event Action<MoveRecord> MovePlayed;
        public event Action PositionReset;
        public event Action Changed;
        public event Action Ended;

        protected void RaiseMove(MoveRecord r) { MovePlayed?.Invoke(r); Changed?.Invoke(); }
        protected void RaiseReset() { PositionReset?.Invoke(); Changed?.Invoke(); }
        protected void RaiseChanged() { Changed?.Invoke(); }
        protected void RaiseEnded() { Changed?.Invoke(); Ended?.Invoke(); }
    }

    /// <summary>Partie gegen die KI oder zu zweit an einem Geraet, mit automatischer Speicherung.</summary>
    public sealed class LocalMatch : Match
    {
        private readonly EngineService _engine;
        private readonly Difficulty _difficulty;
        private readonly EngineSettings _settings;
        private readonly System.Random _random = new System.Random();
        private readonly long[] _clock = new long[2];
        private float _turnStarted;
        private bool _paused, _disposed;
        private int _generation;

        public bool VsAi { get { return Record.Mode == "ai"; } }
        public bool Thinking { get; private set; }
        /// <summary>Fehlermeldung der Engine zur Anzeige.</summary>
        public event Action<string> EngineError;

        public LocalMatch(EngineService engine, GameRecord record)
        {
            _engine = engine;
            Record = record;
            Game = ChessGame.FromUciMoves(record.Moves, record.StartFen);
            ViewSide = record.PlayerColor == Colors.Black ? Side.Black : Side.White;
            _clock[0] = record.WhiteMs; _clock[1] = record.BlackMs;
            _turnStarted = Time.realtimeSinceStartup;
            Result = record.Result; Reason = record.Reason;
            if (VsAi)
            {
                _difficulty = record.Difficulty == "custom" ? null : Difficulty.ById(record.Difficulty);
                _settings = _difficulty != null ? _difficulty.Settings.Clone() : new EngineSettings
                {
                    SkillLevel = record.SkillLevel, Depth = record.SearchDepth, MoveTimeMs = record.ThinkMs, MultiPv = record.SkillLevel < 20 ? 3 : 1, VariationCp = 12
                };
                _engine.NewGame();
            }
        }

        /// <summary>Erst nach dem Verknuepfen der Oberflaeche aufrufen.</summary>
        public void Begin() { Save(); ContinueTurn(); }

        public override string Name(Side side) { return side == Side.White ? Record.White : Record.Black; }
        public override string Subtitle { get { return VsAi ? (_difficulty == null ? "Eigene Stärke" : _difficulty.Name) : "Zwei Spieler"; } }
        public override string Status { get { return _paused ? "Pausiert" : Thinking ? "Computer denkt nach …" : null; } }
        private bool HumanTurn { get { return !VsAi || Game.SideToMove == ViewSide; } }
        public override bool HumanCanMove { get { return !IsOver && !_paused && HumanTurn; } }
        public override bool CanPause { get { return !IsOver; } }
        public override bool CanHint { get { return HumanCanMove; } }
        public override bool CanUndo { get { return !_paused && Game.Ply > (VsAi && ViewSide == Side.Black ? 1 : 0) && (Reason == null || Reason != EndReasons.Resign); } }

        private bool HasClock { get { return Record.BaseSeconds > 0; } }
        private bool ClockRuns { get { return HasClock && !IsOver && !_paused && Game.Ply > 0; } }

        public override long ClockMs(Side side)
        {
            if (!HasClock) return -1;
            long ms = _clock[(int)side];
            if (ClockRuns && Game.SideToMove == side) ms -= (long)((Time.realtimeSinceStartup - _turnStarted) * 1000);
            return Math.Max(0, ms);
        }

        public override bool Paused
        {
            get { return _paused; }
            set
            {
                if (_paused == value || IsOver) return;
                if (value) { Commit(); _paused = true; Save(); }
                else { _paused = false; _turnStarted = Time.realtimeSinceStartup; ContinueTurn(); }
                RaiseChanged();
            }
        }

        private void Commit()
        {
            if (HasClock) { long w = ClockMs(Side.White), b = ClockMs(Side.Black); _clock[0] = w; _clock[1] = b; }
            _turnStarted = Time.realtimeSinceStartup;
        }

        public override bool TryHumanMove(ChessMove move) { return HumanCanMove && Apply(move); }

        private bool Apply(ChessMove move)
        {
            var side = Game.SideToMove;
            Commit();
            MoveRecord r;
            if (!Game.TryMove(move, out r)) return false;
            if (HasClock) _clock[(int)side] += Record.IncrementSeconds * 1000L;
            RaiseMove(r);
            if (Game.IsOver) End(Game.Result, ReasonOf(Game.Status));
            else { Save(); ContinueTurn(); }
            return true;
        }

        private async void ContinueTurn()
        {
            if (IsOver || _paused || HumanTurn) return;
            int generation = ++_generation;
            Thinking = true;
            RaiseChanged();
            float notBefore = Time.realtimeSinceStartup + .45f;
            try
            {
                var s = _settings.Clone();
                if (HasClock) s.MoveTimeMs = (int)Math.Max(30, Math.Min(s.MoveTimeMs, ClockMs(Game.SideToMove) / 25 + Record.IncrementSeconds * 700));
                var result = await _engine.Search(Game.StartFen, Game.UciMoves(), s);
                // Sehr schnelle Antworten kurz zurueckhalten, damit der eigene Zug sichtbar abgeschlossen ist.
                while (Time.realtimeSinceStartup < notBefore && !_disposed) await System.Threading.Tasks.Task.Yield();
                if (_disposed || generation != _generation || _paused || IsOver) return;
                Thinking = false;
                string uci = MoveSelector.Choose(result, s, _random);
                ChessMove move;
                if (ChessMove.TryParseUci(uci, out move) && Apply(move)) return;
                EngineError?.Invoke("Die Engine hat keinen gültigen Zug geliefert.");
            }
            catch (OperationCanceledException) { }
            catch (EngineException e) { if (!_disposed && generation == _generation) { Thinking = false; EngineError?.Invoke(e.Message); RaiseChanged(); } }
        }

        private void StopThinking() { _generation++; if (Thinking) { Thinking = false; _engine.Cancel(); } }

        public override void Undo()
        {
            if (!CanUndo) return;
            StopThinking();
            Commit();
            Result = "*"; Reason = null; Record.Result = "*"; Record.Reason = null;
            Game.Undo();
            // Gegen die KI bis zum eigenen Zug zurueck.
            if (VsAi && Game.SideToMove != ViewSide) Game.Undo();
            Save();
            RaiseReset();
            ContinueTurn();
        }

        public override void Resign()
        {
            if (IsOver) return;
            StopThinking();
            var loser = VsAi ? ViewSide : Game.SideToMove;
            End(loser == Side.White ? "0-1" : "1-0", EndReasons.Resign);
        }

        public override void Update()
        {
            if (!ClockRuns || ClockMs(Game.SideToMove) > 0) return;
            StopThinking();
            var loser = Game.SideToMove;
            Commit();
            if (Game.Position.CanMate(loser.Opponent())) End(loser == Side.White ? "0-1" : "1-0", EndReasons.Timeout);
            else End("1/2-1/2", EndReasons.TimeoutInsufficient);
        }

        private void End(string result, string reason)
        {
            Commit();
            Result = result; Reason = reason;
            Save();
            RaiseEnded();
        }

        private void Save()
        {
            Record.Moves = Game.UciMoves(); Record.Result = Result ?? "*"; Record.Reason = Reason;
            Record.WhiteMs = _clock[0]; Record.BlackMs = _clock[1];
            if (Record.Moves.Count > 0) Storage.SaveGame(Record);
        }

        public override void Dispose()
        {
            if (_disposed) return;
            StopThinking();
            Commit();
            if (!IsOver) Save();
            _disposed = true;
        }

        private static string ReasonOf(GameStatus s)
        {
            switch (s)
            {
                case GameStatus.Checkmate: return EndReasons.Checkmate;
                case GameStatus.Stalemate: return EndReasons.Stalemate;
                case GameStatus.ThreefoldRepetition: return EndReasons.Repetition;
                case GameStatus.FiftyMoveRule: return EndReasons.FiftyMoves;
                default: return EndReasons.InsufficientMaterial;
            }
        }
    }

    /// <summary>Partie, deren verbindlicher Zustand auf einem Server (Internet oder LAN-Host) liegt.</summary>
    public sealed class NetworkMatch : Match
    {
        private readonly NetworkSession _session;
        public RemoteGame Remote { get; private set; }
        public int? RatingDelta { get; private set; }
        public string RematchBy { get; private set; }

        public NetworkMatch(NetworkSession session, RemoteGame remote)
        {
            _session = session;
            Remote = remote;
            Game = remote.Game;
            ViewSide = remote.MySide;
            Record = new GameRecord
            {
                Id = remote.Id, Mode = session.IsLan ? "lan" : "online", StartedAt = DateTime.UtcNow, White = remote.White.Name, Black = remote.Black.Name,
                PlayerColor = remote.MySide == Side.White ? Colors.White : Colors.Black,
                BaseSeconds = remote.TimeControl.BaseSeconds, IncrementSeconds = remote.TimeControl.IncrementSeconds
            };
            remote.OpponentMoved += r => RaiseMove(r);
            remote.Resynced += () => { Game = remote.Game; RaiseReset(); };
            remote.Changed += RaiseChanged;
            remote.Finished += o => Finish(o);
            if (remote.Over != null) { Result = remote.Over.Result; Reason = remote.Over.Reason; }
        }

        private void Finish(GameOver o)
        {
            Result = o.Result; Reason = o.Reason;
            Record.Moves = Game.UciMoves(); Record.Result = o.Result; Record.Reason = o.Reason;
            if (Record.Moves.Count > 1) Storage.SaveGame(Record);
            RaiseEnded();
        }

        public void OnRating(RatingUpdate u) { RatingDelta = u.Delta; RaiseChanged(); }
        public void OnRematch(RematchState s) { RematchBy = s.OfferedBy; RaiseChanged(); }

        public override string Name(Side side)
        {
            var p = side == Side.White ? Remote.White : Remote.Black;
            return p.Rating > 0 && !p.IsGuest ? p.Name + " (" + p.Rating + ")" : p.Name;
        }

        public override string Subtitle { get { return Remote.TimeControl.Display() + (Remote.Rated ? " gewertet" : ""); } }
        public override string Status
        {
            get
            {
                if (_session.Connection.State != ConnectionState.Online && !IsOver) return "Verbindung wird wiederhergestellt …";
                if (!Remote.OpponentOnline && !IsOver) return "Gegner ist getrennt. Warte auf Rückkehr …";
                if (Remote.DrawOfferBy == ViewSide) return "Remis angeboten";
                return null;
            }
        }

        public override bool HumanCanMove { get { return Remote.MyTurn && _session.Connection.State == ConnectionState.Online; } }
        public override bool TryHumanMove(ChessMove move)
        {
            MoveRecord r;
            if (!HumanCanMove || !Remote.TryMove(move, out r)) return false;
            RaiseMove(r);
            return true;
        }
        public override long ClockMs(Side side) { return Remote.TimeControl.Unlimited ? -1 : Remote.RemainingMs(side); }
        public override bool CanOfferDraw { get { return !IsOver && Game.Ply >= 2 && Remote.DrawOfferBy == null; } }
        public override void Resign() { Remote.Resign(); }
        public override void Dispose() { if (IsOver) return; if (_session.Connection.State == ConnectionState.Online) Remote.Resign(); }
    }

    /// <summary>Haelt eine Server- oder LAN-Verbindung und meldet beginnende Partien.</summary>
    public sealed class NetworkSession : IDisposable
    {
        public readonly bool IsLan;
        public readonly ServerConnection Connection;
        public NetworkMatch Match { get; private set; }
        public event Action<NetworkMatch> MatchStarted;
        public event Action<Message> MessageReceived;

        public NetworkSession(bool lan)
        {
            IsLan = lan;
            Connection = new ServerConnection(Platform.CreateSocket);
            Connection.Received += OnMessage;
        }

        private static long Now { get { return (long)(Time.realtimeSinceStartupAsDouble * 1000); } }
        public void Update() { Connection.Update(Now); }

        private void OnMessage(Message m)
        {
            if (Match != null && Match.Remote.Handle(m)) return;
            var state = m as GameState;
            if (state != null)
            {
                Match = new NetworkMatch(this, new RemoteGame(Connection, state, () => Now));
                MatchStarted?.Invoke(Match);
                return;
            }
            if (Match != null && m is RatingUpdate && ((RatingUpdate)m).GameId == Match.Remote.Id) { Match.OnRating((RatingUpdate)m); return; }
            if (Match != null && m is RematchState && ((RematchState)m).GameId == Match.Remote.Id) { Match.OnRematch((RematchState)m); return; }
            MessageReceived?.Invoke(m);
        }

        public void Dispose() { Connection.Dispose(); }
    }
}
