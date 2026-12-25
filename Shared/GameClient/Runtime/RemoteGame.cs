using System;
using ChessMaster.ChessCore;
using ChessMaster.Protocol;

namespace ChessMaster.GameClient
{
    /// <summary>
    /// Clientseitiges Abbild einer Serverpartie. Eigene Zuege werden sofort angezeigt und vom Server bestaetigt
    /// oder durch dessen verbindlichen Zustand ersetzt.
    /// </summary>
    public sealed class RemoteGame
    {
        private readonly ServerConnection _connection;
        private ClockState _clock = new ClockState();
        private long _clockAt;
        private Func<long> _now;

        public RemoteGame(ServerConnection connection, GameState state, Func<long> nowMs)
        {
            _connection = connection;
            _now = nowMs;
            Id = state.GameId; White = state.White; Black = state.Black; TimeControl = state.TimeControl; Rated = state.Rated;
            MySide = state.White.Id == connection.Me.Id ? Side.White : Side.Black;
            Load(state);
        }

        public string Id { get; private set; }
        public PlayerInfo White { get; private set; }
        public PlayerInfo Black { get; private set; }
        public TimeControl TimeControl { get; private set; }
        public bool Rated { get; private set; }
        public Side MySide { get; private set; }
        public ChessGame Game { get; private set; }
        public GameOver Over { get; private set; }
        public Side? DrawOfferBy { get; private set; }
        public bool OpponentOnline { get; private set; }
        /// <summary>Zug gesendet, aber noch nicht bestaetigt.</summary>
        public bool Pending { get; private set; }
        public bool MyTurn { get { return Over == null && !Pending && !Game.IsOver && Game.SideToMove == MySide; } }

        /// <summary>Gegnerischer Zug wurde ausgefuehrt.</summary>
        public event Action<MoveRecord> OpponentMoved;
        /// <summary>Stellung wurde vollstaendig ersetzt (Wiederverbindung oder abgelehnter Zug).</summary>
        public event Action Resynced;
        public event Action Changed;
        public event Action<GameOver> Finished;

        public long RemainingMs(Side side)
        {
            long ms = side == Side.White ? _clock.WhiteMs : _clock.BlackMs;
            if (_clock.Running == (side == Side.White ? Colors.White : Colors.Black)) ms -= _now() - _clockAt;
            return Math.Max(0, ms);
        }

        public bool TryMove(ChessMove move, out MoveRecord record)
        {
            record = null;
            int ply = Game.Ply;
            if (!MyTurn || !Game.TryMove(move, out record)) return false;
            Pending = true;
            _connection.Send(new MoveRequest { GameId = Id, Uci = record.Uci, Ply = ply });
            return true;
        }

        public void Resign() { _connection.Send(new Resign { GameId = Id }); }
        public void Draw(string action) { _connection.Send(new DrawAction { GameId = Id, Action = action }); }
        public void RequestRematch() { _connection.Send(new RematchRequest { GameId = Id }); }

        /// <summary>Verarbeitet Nachrichten zu dieser Partie; true, wenn die Nachricht verbraucht wurde.</summary>
        public bool Handle(Message message)
        {
            var state = message as GameState;
            if (state != null)
            {
                if (state.GameId != Id) return false;
                bool same = Game != null && !Pending && string.Join(" ", Game.UciMoves()) == string.Join(" ", state.Moves);
                bool wasOver = Over != null;
                Load(state);
                if (!same) Resynced?.Invoke();
                Changed?.Invoke();
                if (!wasOver && Over != null) Finished?.Invoke(Over);
                return true;
            }
            var moved = message as MoveMade;
            if (moved != null) { if (moved.GameId != Id) return false; OnMoved(moved); return true; }
            var draw = message as DrawState;
            if (draw != null)
            {
                if (draw.GameId != Id) return false;
                DrawOfferBy = ParseSide(draw.OfferedBy);
                Changed?.Invoke();
                return true;
            }
            var opponent = message as OpponentStatus;
            if (opponent != null) { if (opponent.GameId != Id) return false; OpponentOnline = opponent.Online; Changed?.Invoke(); return true; }
            var over = message as GameOver;
            if (over != null)
            {
                if (over.GameId != Id || Over != null) return over.GameId == Id;
                Pending = false; DrawOfferBy = null; Over = over;
                SetClock(over.Clock);
                Changed?.Invoke();
                Finished?.Invoke(over);
                return true;
            }
            return false;
        }

        private void OnMoved(MoveMade m)
        {
            SetClock(m.Clock);
            if (m.Ply == Game.Ply && Game.LastMove != null && Game.LastMove.Uci == m.Uci) { Pending = false; Changed?.Invoke(); return; }
            MoveRecord record;
            if (!Pending && m.Ply == Game.Ply + 1 && Game.TryMove(m.Uci, out record))
            {
                Changed?.Invoke();
                OpponentMoved?.Invoke(record);
                return;
            }
            _connection.Send(new SyncRequest { GameId = Id });
        }

        private void Load(GameState state)
        {
            Game = ChessGame.FromUciMoves(state.Moves);
            Over = state.Over;
            Pending = false;
            DrawOfferBy = ParseSide(state.DrawOfferBy);
            OpponentOnline = state.OpponentOnline;
            SetClock(state.Clock);
        }

        private void SetClock(ClockState clock) { if (clock != null) { _clock = clock; _clockAt = _now(); } }

        private static Side? ParseSide(string color)
        {
            if (color == Colors.White) return Side.White;
            if (color == Colors.Black) return Side.Black;
            return null;
        }
    }
}
