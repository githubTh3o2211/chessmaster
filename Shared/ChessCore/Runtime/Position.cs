using System;
using System.Collections.Generic;
using System.Text;

namespace ChessMaster.ChessCore
{
    /// <summary>Stellung mit legaler Zuggenerierung. Zuege werden per Make/Unmake ausgefuehrt.</summary>
    public sealed class Position
    {
        public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

        private const int WK = 1, WQ = 2, BK = 4, BQ = 8;
        private static readonly int[][] KnightTargets = Leaper(new[] { 1, 2, 2, 1, -1, -2, -2, -1 }, new[] { 2, 1, -1, -2, -2, -1, 1, 2 });
        private static readonly int[][] KingTargets = Leaper(new[] { 1, 1, 1, 0, 0, -1, -1, -1 }, new[] { 1, 0, -1, 1, -1, 1, 0, -1 });
        /// <summary>Strahlen [Feld][Richtung]; Richtungen 0-3 gerade, 4-7 diagonal.</summary>
        private static readonly int[][][] Rays = BuildRays();
        private static readonly int[] CastleMask = BuildCastleMask();

        private readonly byte[] _board = new byte[64];
        private readonly int[] _king = { Square.None, Square.None };
        private int _castling;
        private int _epSquare = Square.None;

        public Side SideToMove { get; private set; }
        public int HalfmoveClock { get; private set; }
        public int FullmoveNumber { get; private set; }

        internal struct Undo
        {
            public byte Moved, Captured;
            public int CapturedSquare, Castling, Ep, Halfmove, Fullmove;
        }

        public Position() { Load(StartFen); }
        public Position(string fen) { Load(fen); }

        public Piece this[int square] { get { return new Piece(_board[square]); } }
        public int KingSquare(Side side) { return _king[(int)side]; }
        public bool InCheck { get { return IsAttacked(_king[(int)SideToMove], SideToMove.Opponent()); } }

        // ---------- FEN ----------

        private void Load(string fen)
        {
            if (fen == null) throw new FormatException("FEN fehlt.");
            var parts = fen.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) throw new FormatException("FEN ist unvollstaendig.");
            var ranks = parts[0].Split('/');
            if (ranks.Length != 8) throw new FormatException("FEN benoetigt acht Reihen.");
            int whiteKings = 0, blackKings = 0;
            for (int i = 0; i < 8; i++)
            {
                int rank = 7 - i, file = 0;
                foreach (char c in ranks[i])
                {
                    if (c >= '1' && c <= '8') { file += c - '0'; continue; }
                    int kind = " PNBRQK".IndexOf(char.ToUpperInvariant(c));
                    if (kind < 1 || file > 7) throw new FormatException("Ungueltiges Zeichen in FEN.");
                    var side = char.IsUpper(c) ? Side.White : Side.Black;
                    if (kind == 1 && (rank == 0 || rank == 7)) throw new FormatException("Bauer auf Grundreihe.");
                    int sq = Square.Of(file++, rank);
                    _board[sq] = new Piece(side, (PieceKind)kind).Code;
                    if (kind == 6) { _king[(int)side] = sq; if (side == Side.White) whiteKings++; else blackKings++; }
                }
                if (file != 8) throw new FormatException("FEN-Reihe hat nicht acht Felder.");
            }
            if (whiteKings != 1 || blackKings != 1) throw new FormatException("Jede Seite benoetigt genau einen Koenig.");
            if (parts[1] != "w" && parts[1] != "b") throw new FormatException("Ungueltige Zugseite.");
            SideToMove = parts[1] == "w" ? Side.White : Side.Black;

            string castling = parts.Length > 2 ? parts[2] : "-";
            if (castling != "-")
            {
                foreach (char c in castling)
                {
                    int flag = c == 'K' ? WK : c == 'Q' ? WQ : c == 'k' ? BK : c == 'q' ? BQ : 0;
                    if (flag == 0) throw new FormatException("Ungueltige Rochaderechte.");
                    _castling |= flag;
                }
            }
            // Rechte ohne passende Figuren verwerfen.
            byte wk = new Piece(Side.White, PieceKind.King).Code, wr = new Piece(Side.White, PieceKind.Rook).Code;
            byte bk = new Piece(Side.Black, PieceKind.King).Code, br = new Piece(Side.Black, PieceKind.Rook).Code;
            if (_board[4] != wk || _board[7] != wr) _castling &= ~WK;
            if (_board[4] != wk || _board[0] != wr) _castling &= ~WQ;
            if (_board[60] != bk || _board[63] != br) _castling &= ~BK;
            if (_board[60] != bk || _board[56] != br) _castling &= ~BQ;

            if (parts.Length > 3 && parts[3] != "-")
            {
                int ep;
                if (!Square.TryParse(parts[3], 0, out ep) || parts[3].Length != 2 || Square.Rank(ep) != (SideToMove == Side.White ? 5 : 2))
                    throw new FormatException("Ungueltiges En-passant-Feld.");
                int pawn = ep + (SideToMove == Side.White ? -8 : 8);
                if (_board[pawn] == new Piece(SideToMove.Opponent(), PieceKind.Pawn).Code && _board[ep] == 0) _epSquare = ep;
            }
            int half = 0, full = 1;
            if (parts.Length > 4 && (!int.TryParse(parts[4], out half) || half < 0)) throw new FormatException("Ungueltiger Halbzugzaehler.");
            if (parts.Length > 5 && (!int.TryParse(parts[5], out full) || full < 0)) throw new FormatException("Ungueltige Zugnummer.");
            HalfmoveClock = half;
            FullmoveNumber = Math.Max(1, full);
            if (IsAttacked(_king[(int)SideToMove.Opponent()], SideToMove)) throw new FormatException("Die nicht ziehende Seite steht im Schach.");
        }

        public string ToFen() { return Key() + " " + HalfmoveClock + " " + FullmoveNumber; }

        /// <summary>
        /// Stellungsschluessel fuer die Wiederholungsregel: Brett, Zugrecht, Rochaderechte und En-passant-Feld,
        /// letzteres nur, wenn der Schlag tatsaechlich legal ist (FIDE 9.2.3).
        /// </summary>
        public string Key()
        {
            var sb = new StringBuilder(80);
            for (int r = 7; r >= 0; r--)
            {
                int empty = 0;
                for (int f = 0; f < 8; f++)
                {
                    var p = new Piece(_board[Square.Of(f, r)]);
                    if (p.IsEmpty) { empty++; continue; }
                    if (empty > 0) { sb.Append(empty); empty = 0; }
                    sb.Append(p.FenChar);
                }
                if (empty > 0) sb.Append(empty);
                if (r > 0) sb.Append('/');
            }
            sb.Append(SideToMove == Side.White ? " w " : " b ");
            if (_castling == 0) sb.Append('-');
            else
            {
                if ((_castling & WK) != 0) sb.Append('K');
                if ((_castling & WQ) != 0) sb.Append('Q');
                if ((_castling & BK) != 0) sb.Append('k');
                if ((_castling & BQ) != 0) sb.Append('q');
            }
            sb.Append(' ').Append(HasLegalEnPassant() ? Square.Name(_epSquare) : "-");
            return sb.ToString();
        }

        private bool HasLegalEnPassant()
        {
            if (_epSquare == Square.None) return false;
            foreach (var m in LegalMoves())
                if (m.To == _epSquare && (_board[m.From] & 7) == (int)PieceKind.Pawn && Square.File(m.From) != Square.File(m.To)) return true;
            return false;
        }

        // ---------- Angriffe ----------

        public bool IsAttacked(int square, Side by)
        {
            int color = (int)by << 3;
            int file = Square.File(square), rank = Square.Rank(square);
            int pawnRank = rank + (by == Side.White ? -1 : 1);
            if (pawnRank >= 0 && pawnRank < 8)
            {
                if (file > 0 && _board[Square.Of(file - 1, pawnRank)] == (color | 1)) return true;
                if (file < 7 && _board[Square.Of(file + 1, pawnRank)] == (color | 1)) return true;
            }
            foreach (int t in KnightTargets[square]) if (_board[t] == (color | 2)) return true;
            foreach (int t in KingTargets[square]) if (_board[t] == (color | 6)) return true;
            var rays = Rays[square];
            for (int d = 0; d < 8; d++)
            {
                int slider = d < 4 ? 4 : 3;
                foreach (int t in rays[d])
                {
                    int p = _board[t];
                    if (p == 0) continue;
                    if (p == (color | slider) || p == (color | 5)) return true;
                    break;
                }
            }
            return false;
        }

        /// <summary>Alle Felder mit Figuren der Seite, die das Feld angreifen (ohne Beruecksichtigung von Fesselungen).</summary>
        public List<int> AttackersOf(int square, Side by)
        {
            var result = new List<int>();
            int color = (int)by << 3;
            int file = Square.File(square), pawnRank = Square.Rank(square) + (by == Side.White ? -1 : 1);
            if (pawnRank >= 0 && pawnRank < 8)
                for (int df = -1; df <= 1; df += 2)
                    if (file + df >= 0 && file + df < 8 && _board[Square.Of(file + df, pawnRank)] == (color | 1)) result.Add(Square.Of(file + df, pawnRank));
            foreach (int t in KnightTargets[square]) if (_board[t] == (color | 2)) result.Add(t);
            foreach (int t in KingTargets[square]) if (_board[t] == (color | 6)) result.Add(t);
            for (int d = 0; d < 8; d++)
                foreach (int t in Rays[square][d])
                {
                    int p = _board[t];
                    if (p == 0) continue;
                    if (p == (color | (d < 4 ? 4 : 3)) || p == (color | 5)) result.Add(t);
                    break;
                }
            return result;
        }

        // ---------- Zuggenerierung ----------

        public List<ChessMove> LegalMoves()
        {
            var pseudo = new List<ChessMove>(64);
            GeneratePseudo(pseudo);
            var legal = new List<ChessMove>(pseudo.Count);
            var us = SideToMove;
            foreach (var m in pseudo)
            {
                Undo u;
                Make(m, out u);
                if (!IsAttacked(_king[(int)us], us.Opponent())) legal.Add(m);
                Unmake(m, u);
            }
            return legal;
        }

        private void GeneratePseudo(List<ChessMove> moves)
        {
            int color = (int)SideToMove << 3;
            for (int from = 0; from < 64; from++)
            {
                int p = _board[from];
                if (p == 0 || (p & 8) != color) continue;
                switch (p & 7)
                {
                    case 1: PawnMoves(from, moves); break;
                    case 2: Leap(from, KnightTargets[from], color, moves); break;
                    case 3: Slide(from, 4, 8, color, moves); break;
                    case 4: Slide(from, 0, 4, color, moves); break;
                    case 5: Slide(from, 0, 8, color, moves); break;
                    case 6: Leap(from, KingTargets[from], color, moves); Castles(from, moves); break;
                }
            }
        }

        private void Leap(int from, int[] targets, int color, List<ChessMove> moves)
        {
            foreach (int to in targets)
                if (_board[to] == 0 || (_board[to] & 8) != color) moves.Add(new ChessMove(from, to));
        }

        private void Slide(int from, int first, int last, int color, List<ChessMove> moves)
        {
            for (int d = first; d < last; d++)
                foreach (int to in Rays[from][d])
                {
                    if (_board[to] == 0) { moves.Add(new ChessMove(from, to)); continue; }
                    if ((_board[to] & 8) != color) moves.Add(new ChessMove(from, to));
                    break;
                }
        }

        private void PawnMoves(int from, List<ChessMove> moves)
        {
            bool white = SideToMove == Side.White;
            int step = white ? 8 : -8, file = Square.File(from), rank = Square.Rank(from);
            int one = from + step;
            if (_board[one] == 0)
            {
                AddPawn(from, one, moves);
                if (rank == (white ? 1 : 6) && _board[one + step] == 0) moves.Add(new ChessMove(from, one + step));
            }
            int enemy = white ? 8 : 0;
            for (int df = -1; df <= 1; df += 2)
            {
                if (file + df < 0 || file + df > 7) continue;
                int to = one + df;
                if ((_board[to] != 0 && (_board[to] & 8) == enemy) || to == _epSquare) AddPawn(from, to, moves);
            }
        }

        private static void AddPawn(int from, int to, List<ChessMove> moves)
        {
            int rank = Square.Rank(to);
            if (rank != 0 && rank != 7) { moves.Add(new ChessMove(from, to)); return; }
            moves.Add(new ChessMove(from, to, PieceKind.Queen));
            moves.Add(new ChessMove(from, to, PieceKind.Rook));
            moves.Add(new ChessMove(from, to, PieceKind.Bishop));
            moves.Add(new ChessMove(from, to, PieceKind.Knight));
        }

        private void Castles(int from, List<ChessMove> moves)
        {
            bool white = SideToMove == Side.White;
            int home = white ? 4 : 60;
            int rights = white ? _castling & 3 : (_castling >> 2) & 3;
            if (from != home || rights == 0) return;
            var enemy = SideToMove.Opponent();
            if (IsAttacked(home, enemy)) return;
            // Durchgangsfeld hier pruefen; das Zielfeld prueft die allgemeine Legalitaetspruefung.
            if ((rights & 1) != 0 && _board[home + 1] == 0 && _board[home + 2] == 0 && !IsAttacked(home + 1, enemy))
                moves.Add(new ChessMove(home, home + 2));
            if ((rights & 2) != 0 && _board[home - 1] == 0 && _board[home - 2] == 0 && _board[home - 3] == 0 && !IsAttacked(home - 1, enemy))
                moves.Add(new ChessMove(home, home - 2));
        }

        // ---------- Ausfuehren ----------

        internal void Make(ChessMove m, out Undo u)
        {
            byte moved = _board[m.From];
            int kind = moved & 7;
            u.Moved = moved;
            u.Castling = _castling; u.Ep = _epSquare; u.Halfmove = HalfmoveClock; u.Fullmove = FullmoveNumber;
            u.CapturedSquare = m.To;
            if (kind == 1 && m.To == _epSquare) u.CapturedSquare = m.To + (SideToMove == Side.White ? -8 : 8);
            u.Captured = _board[u.CapturedSquare];

            _board[u.CapturedSquare] = 0;
            _board[m.From] = 0;
            _board[m.To] = m.Promotion == PieceKind.None ? moved : new Piece(SideToMove, m.Promotion).Code;
            _epSquare = Square.None;
            if (kind == 1 && Math.Abs(m.To - m.From) == 16) _epSquare = (m.From + m.To) / 2;
            if (kind == 6)
            {
                _king[(int)SideToMove] = m.To;
                int delta = m.To - m.From;
                if (delta == 2) { _board[m.To - 1] = _board[m.To + 1]; _board[m.To + 1] = 0; }
                else if (delta == -2) { _board[m.To + 1] = _board[m.To - 2]; _board[m.To - 2] = 0; }
            }
            _castling &= CastleMask[m.From] & CastleMask[m.To];
            HalfmoveClock = kind == 1 || u.Captured != 0 ? 0 : HalfmoveClock + 1;
            if (SideToMove == Side.Black) FullmoveNumber++;
            SideToMove = SideToMove.Opponent();
        }

        internal void Unmake(ChessMove m, Undo u)
        {
            SideToMove = SideToMove.Opponent();
            if ((u.Moved & 7) == 6)
            {
                _king[(int)SideToMove] = m.From;
                int delta = m.To - m.From;
                if (delta == 2) { _board[m.To + 1] = _board[m.To - 1]; _board[m.To - 1] = 0; }
                else if (delta == -2) { _board[m.To - 2] = _board[m.To + 1]; _board[m.To + 1] = 0; }
            }
            _board[m.To] = 0;
            _board[m.From] = u.Moved;
            if (u.Captured != 0) _board[u.CapturedSquare] = u.Captured;
            _castling = u.Castling; _epSquare = u.Ep; HalfmoveClock = u.Halfmove; FullmoveNumber = u.Fullmove;
        }

        /// <summary>Zaehlt alle legalen Zugfolgen der angegebenen Tiefe (Korrektheitstest).</summary>
        public long Perft(int depth)
        {
            var moves = LegalMoves();
            if (depth <= 1) return depth == 1 ? moves.Count : 1;
            long nodes = 0;
            foreach (var m in moves)
            {
                Undo u;
                Make(m, out u);
                nodes += Perft(depth - 1);
                Unmake(m, u);
            }
            return nodes;
        }

        // ---------- Material ----------

        /// <summary>Kann die Seite theoretisch noch mattsetzen (auch mit Hilfe des Gegners)?</summary>
        public bool CanMate(Side side)
        {
            int own = 0, knights = 0, bishops = 0, enemyOther = 0;
            bool allPawnOrKnight = false, lightBishop = false, darkBishop = false;
            for (int sq = 0; sq < 64; sq++)
            {
                var p = new Piece(_board[sq]);
                if (p.IsEmpty) continue;
                if (p.Kind == PieceKind.Pawn || p.Kind == PieceKind.Knight) allPawnOrKnight = true;
                if (p.Kind == PieceKind.Bishop) { if (Square.IsLight(sq)) lightBishop = true; else darkBishop = true; }
                if (p.Side == side)
                {
                    own++;
                    if (p.Kind == PieceKind.Pawn || p.Kind == PieceKind.Rook || p.Kind == PieceKind.Queen) return true;
                    if (p.Kind == PieceKind.Knight) knights++;
                    if (p.Kind == PieceKind.Bishop) bishops++;
                }
                else if (p.Kind != PieceKind.King && p.Kind != PieceKind.Queen) enemyOther++;
            }
            if (knights > 0) return own > 2 || enemyOther > 0;
            if (bishops > 0) return (lightBishop && darkBishop) || allPawnOrKnight;
            return false;
        }

        public bool IsInsufficientMaterial { get { return !CanMate(Side.White) && !CanMate(Side.Black); } }

        // ---------- Tabellen ----------

        private static int[][] Leaper(int[] df, int[] dr)
        {
            var table = new int[64][];
            for (int sq = 0; sq < 64; sq++)
            {
                var list = new List<int>();
                for (int i = 0; i < df.Length; i++)
                {
                    int f = Square.File(sq) + df[i], r = Square.Rank(sq) + dr[i];
                    if (f >= 0 && f < 8 && r >= 0 && r < 8) list.Add(Square.Of(f, r));
                }
                table[sq] = list.ToArray();
            }
            return table;
        }

        private static int[][][] BuildRays()
        {
            int[] df = { 1, -1, 0, 0, 1, 1, -1, -1 }, dr = { 0, 0, 1, -1, 1, -1, 1, -1 };
            var table = new int[64][][];
            for (int sq = 0; sq < 64; sq++)
            {
                table[sq] = new int[8][];
                for (int d = 0; d < 8; d++)
                {
                    var list = new List<int>();
                    int f = Square.File(sq) + df[d], r = Square.Rank(sq) + dr[d];
                    while (f >= 0 && f < 8 && r >= 0 && r < 8) { list.Add(Square.Of(f, r)); f += df[d]; r += dr[d]; }
                    table[sq][d] = list.ToArray();
                }
            }
            return table;
        }

        private static int[] BuildCastleMask()
        {
            var mask = new int[64];
            for (int i = 0; i < 64; i++) mask[i] = 15;
            mask[4] = ~(WK | WQ) & 15; mask[7] = ~WK & 15; mask[0] = ~WQ & 15;
            mask[60] = ~(BK | BQ) & 15; mask[63] = ~BK & 15; mask[56] = ~BQ & 15;
            return mask;
        }
    }
}
