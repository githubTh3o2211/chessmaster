using System;
using System.Collections.Generic;
using System.Text;

namespace ChessMaster.ChessCore
{
    /// <summary>
    /// Vollstaendige Partie mit Zughistorie. Dreifache Stellungswiederholung und 50-Zuege-Regel beenden
    /// die Partie automatisch (uebliche Online-Regelung), statt eine Reklamation abzuwarten.
    /// </summary>
    public sealed class ChessGame
    {
        private readonly Position _position;
        private readonly List<MoveRecord> _history = new List<MoveRecord>();
        private readonly List<Position.Undo> _undo = new List<Position.Undo>();
        private readonly List<string> _keys = new List<string>();
        private List<ChessMove> _legal;

        public ChessGame() : this(null) { }

        public ChessGame(string fen)
        {
            StartFen = string.IsNullOrEmpty(fen) ? Position.StartFen : fen;
            _position = new Position(StartFen);
            StartFen = _position.ToFen();
            _keys.Add(_position.Key());
            Refresh();
        }

        public string StartFen { get; private set; }
        public bool IsStandardStart { get { return StartFen == Position.StartFen; } }
        public Position Position { get { return _position; } }
        public Side SideToMove { get { return _position.SideToMove; } }
        public Piece this[int square] { get { return _position[square]; } }
        public IReadOnlyList<MoveRecord> History { get { return _history; } }
        public MoveRecord LastMove { get { return _history.Count == 0 ? null : _history[_history.Count - 1]; } }
        public int Ply { get { return _history.Count; } }
        public string Fen { get { return _position.ToFen(); } }
        public GameStatus Status { get; private set; }
        public bool IsOver { get { return Status != GameStatus.InProgress; } }
        public bool InCheck { get; private set; }
        public IReadOnlyList<ChessMove> LegalMoves { get { return _legal; } }

        /// <summary>1-0, 0-1, 1/2-1/2 oder * nach der Brettstellung.</summary>
        public string Result
        {
            get
            {
                if (Status == GameStatus.InProgress) return "*";
                if (Status == GameStatus.Checkmate) return SideToMove == Side.White ? "0-1" : "1-0";
                return "1/2-1/2";
            }
        }

        public List<ChessMove> LegalMovesFrom(int square)
        {
            var list = new List<ChessMove>();
            if (IsOver) return list;
            foreach (var m in _legal) if (m.From == square) list.Add(m);
            return list;
        }

        public bool IsLegal(ChessMove move) { return !IsOver && _legal.Contains(move); }

        public bool NeedsPromotion(int from, int to)
        {
            foreach (var m in _legal) if (m.From == from && m.To == to && m.Promotion != PieceKind.None) return true;
            return false;
        }

        public bool TryMove(string uci, out MoveRecord record)
        {
            record = null;
            ChessMove move;
            return ChessMove.TryParseUci(uci, out move) && TryMove(move, out record);
        }

        public bool TryMove(ChessMove move, out MoveRecord record)
        {
            record = null;
            if (!IsLegal(move)) return false;

            var piece = _position[move.From];
            var r = new MoveRecord { Move = move, Piece = piece, FenBefore = _position.ToFen(), Ply = _history.Count + 1 };
            string san = San.Body(_position, _legal, move);
            Position.Undo u;
            _position.Make(move, out u);
            if (u.Captured != 0) { r.Captured = new Piece(u.Captured); r.CapturedSquare = u.CapturedSquare; r.IsEnPassant = u.CapturedSquare != move.To; }
            if (piece.Kind == PieceKind.King && Math.Abs(move.To - move.From) == 2)
            {
                r.IsCastle = true;
                r.RookFrom = move.To > move.From ? move.To + 1 : move.To - 2;
                r.RookTo = move.To > move.From ? move.To - 1 : move.To + 1;
            }
            _history.Add(r);
            _undo.Add(u);
            _keys.Add(_position.Key());
            Refresh();
            r.IsCheck = InCheck;
            r.IsMate = Status == GameStatus.Checkmate;
            r.San = san + (r.IsMate ? "#" : r.IsCheck ? "+" : "");
            r.FenAfter = _position.ToFen();
            record = r;
            return true;
        }

        public bool TryMoveSan(string san, out MoveRecord record)
        {
            record = null;
            ChessMove move;
            return !IsOver && San.TryParse(_position, _legal, san, out move) && TryMove(move, out record);
        }

        public bool Undo()
        {
            if (_history.Count == 0) return false;
            int i = _history.Count - 1;
            _position.Unmake(_history[i].Move, _undo[i]);
            _history.RemoveAt(i);
            _undo.RemoveAt(i);
            _keys.RemoveAt(_keys.Count - 1);
            Refresh();
            return true;
        }

        /// <summary>Wie oft kam die aktuelle Stellung bereits vor (einschliesslich jetzt)?</summary>
        public int RepetitionCount
        {
            get
            {
                int n = 0;
                string key = _keys[_keys.Count - 1];
                foreach (string k in _keys) if (k == key) n++;
                return n;
            }
        }

        private void Refresh()
        {
            _legal = _position.LegalMoves();
            InCheck = _position.InCheck;
            if (_legal.Count == 0) Status = InCheck ? GameStatus.Checkmate : GameStatus.Stalemate;
            else if (_position.IsInsufficientMaterial) Status = GameStatus.InsufficientMaterial;
            else if (RepetitionCount >= 3) Status = GameStatus.ThreefoldRepetition;
            else if (_position.HalfmoveClock >= 100) Status = GameStatus.FiftyMoveRule;
            else Status = GameStatus.InProgress;
        }

        public static ChessGame FromUciMoves(IEnumerable<string> moves, string startFen = null)
        {
            var game = new ChessGame(startFen);
            foreach (string uci in moves)
            {
                MoveRecord r;
                if (!game.TryMove(uci, out r)) throw new FormatException("Illegaler Zug: " + uci);
            }
            return game;
        }

        public List<string> UciMoves()
        {
            var list = new List<string>(_history.Count);
            foreach (var r in _history) list.Add(r.Uci);
            return list;
        }
    }

    /// <summary>Standard Algebraic Notation.</summary>
    public static class San
    {
        internal static string Body(Position pos, IReadOnlyList<ChessMove> legal, ChessMove move)
        {
            var piece = pos[move.From];
            if (piece.Kind == PieceKind.King && Math.Abs(move.To - move.From) == 2) return move.To > move.From ? "O-O" : "O-O-O";
            var sb = new StringBuilder(8);
            bool capture = !pos[move.To].IsEmpty;
            if (piece.Kind == PieceKind.Pawn)
            {
                capture |= Square.File(move.From) != Square.File(move.To);
                if (capture) sb.Append((char)('a' + Square.File(move.From)));
            }
            else
            {
                sb.Append(char.ToUpperInvariant(piece.FenChar));
                bool ambiguous = false, sameFile = false, sameRank = false;
                foreach (var m in legal)
                {
                    if (m.To != move.To || m.From == move.From || pos[m.From] != piece) continue;
                    ambiguous = true;
                    if (Square.File(m.From) == Square.File(move.From)) sameFile = true;
                    if (Square.Rank(m.From) == Square.Rank(move.From)) sameRank = true;
                }
                if (ambiguous)
                {
                    if (!sameFile || sameRank) sb.Append((char)('a' + Square.File(move.From)));
                    if (sameFile) sb.Append((char)('1' + Square.Rank(move.From)));
                }
            }
            if (capture) sb.Append('x');
            sb.Append(Square.Name(move.To));
            if (move.Promotion != PieceKind.None) sb.Append('=').Append(" PNBRQK"[(int)move.Promotion]);
            return sb.ToString();
        }

        /// <summary>Tolerantes Einlesen: Schachzeichen, Bewertungssymbole, 0-0 und fehlendes "=" werden akzeptiert.</summary>
        public static bool TryParse(Position pos, IReadOnlyList<ChessMove> legal, string san, out ChessMove move)
        {
            move = default(ChessMove);
            if (string.IsNullOrEmpty(san)) return false;
            string s = san.Trim().TrimEnd('+', '#', '!', '?').Replace("0-0-0", "O-O-O").Replace("0-0", "O-O");
            if (s == "O-O" || s == "O-O-O")
            {
                int delta = s == "O-O" ? 2 : -2;
                foreach (var m in legal)
                    if (pos[m.From].Kind == PieceKind.King && m.To - m.From == delta) { move = m; return true; }
                return false;
            }
            s = s.Replace("x", "").Replace("=", "").Replace("-", "");
            var kind = PieceKind.Pawn;
            int k = s.Length > 0 ? " PNBRQK".IndexOf(s[0]) : -1;
            if (k > 0) { kind = (PieceKind)k; s = s.Substring(1); }
            var promotion = PieceKind.None;
            if (kind == PieceKind.Pawn && s.Length > 2 && "NBRQ".IndexOf(s[s.Length - 1]) >= 0)
            {
                promotion = (PieceKind)" PNBRQK".IndexOf(s[s.Length - 1]);
                s = s.Substring(0, s.Length - 1);
            }
            int to;
            if (s.Length < 2 || s.Length > 4 || !Square.TryParse(s, s.Length - 2, out to)) return false;
            int file = -1, rank = -1;
            for (int i = 0; i < s.Length - 2; i++)
            {
                char c = s[i];
                if (c >= 'a' && c <= 'h') file = c - 'a';
                else if (c >= '1' && c <= '8') rank = c - '1';
                else return false;
            }
            int matches = 0;
            foreach (var m in legal)
            {
                if (m.To != to || pos[m.From].Kind != kind || m.Promotion != promotion) continue;
                if (file >= 0 && Square.File(m.From) != file) continue;
                if (rank >= 0 && Square.Rank(m.From) != rank) continue;
                move = m;
                matches++;
            }
            return matches == 1;
        }
    }
}
