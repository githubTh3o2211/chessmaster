using System;

namespace ChessMaster.ChessCore
{
    public enum Side { White = 0, Black = 1 }
    public enum PieceKind { None = 0, Pawn = 1, Knight = 2, Bishop = 3, Rook = 4, Queen = 5, King = 6 }

    public static class SideExtensions
    {
        public static Side Opponent(this Side side) { return side == Side.White ? Side.Black : Side.White; }
    }

    /// <summary>Figur auf einem Feld; default(Piece) ist ein leeres Feld.</summary>
    public readonly struct Piece : IEquatable<Piece>
    {
        internal readonly byte Code;
        internal Piece(byte code) { Code = code; }
        public Piece(Side side, PieceKind kind) { Code = (byte)(((int)side << 3) | (int)kind); }
        public bool IsEmpty { get { return Code == 0; } }
        public Side Side { get { return (Side)(Code >> 3); } }
        public PieceKind Kind { get { return (PieceKind)(Code & 7); } }
        public char FenChar { get { char c = " PNBRQK"[Code & 7]; return Side == Side.White ? c : char.ToLowerInvariant(c); } }
        public bool Equals(Piece other) { return Code == other.Code; }
        public override bool Equals(object obj) { return obj is Piece && Equals((Piece)obj); }
        public override int GetHashCode() { return Code; }
        public static bool operator ==(Piece a, Piece b) { return a.Code == b.Code; }
        public static bool operator !=(Piece a, Piece b) { return a.Code != b.Code; }
        public override string ToString() { return IsEmpty ? "." : FenChar.ToString(); }
    }

    /// <summary>Felder sind 0..63 mit a1 = 0, b1 = 1, h8 = 63.</summary>
    public static class Square
    {
        public const int None = -1;
        public static int Of(int file, int rank) { return rank * 8 + file; }
        public static int File(int square) { return square & 7; }
        public static int Rank(int square) { return square >> 3; }
        public static bool IsLight(int square) { return ((File(square) + Rank(square)) & 1) == 1; }
        public static string Name(int square) { return square < 0 ? "-" : new string(new[] { (char)('a' + File(square)), (char)('1' + Rank(square)) }); }

        public static bool TryParse(string text, int offset, out int square)
        {
            square = None;
            if (text == null || text.Length < offset + 2) return false;
            int f = text[offset] - 'a', r = text[offset + 1] - '1';
            if (f < 0 || f > 7 || r < 0 || r > 7) return false;
            square = Of(f, r);
            return true;
        }
    }

    /// <summary>Zug in UCI-Semantik (Rochade als Koenigszug ueber zwei Felder).</summary>
    public readonly struct ChessMove : IEquatable<ChessMove>
    {
        public readonly int From;
        public readonly int To;
        public readonly PieceKind Promotion;

        public ChessMove(int from, int to, PieceKind promotion = PieceKind.None) { From = from; To = to; Promotion = promotion; }

        public string Uci
        {
            get
            {
                string s = Square.Name(From) + Square.Name(To);
                return Promotion == PieceKind.None ? s : s + " pnbrqk"[(int)Promotion];
            }
        }

        public static bool TryParseUci(string text, out ChessMove move)
        {
            move = default(ChessMove);
            int from, to;
            if (text == null || text.Length < 4 || text.Length > 5) return false;
            if (!Square.TryParse(text, 0, out from) || !Square.TryParse(text, 2, out to) || from == to) return false;
            var promotion = PieceKind.None;
            if (text.Length == 5)
            {
                switch (text[4])
                {
                    case 'q': promotion = PieceKind.Queen; break;
                    case 'r': promotion = PieceKind.Rook; break;
                    case 'b': promotion = PieceKind.Bishop; break;
                    case 'n': promotion = PieceKind.Knight; break;
                    default: return false;
                }
            }
            move = new ChessMove(from, to, promotion);
            return true;
        }

        public bool Equals(ChessMove other) { return From == other.From && To == other.To && Promotion == other.Promotion; }
        public override bool Equals(object obj) { return obj is ChessMove && Equals((ChessMove)obj); }
        public override int GetHashCode() { return From | (To << 6) | ((int)Promotion << 12); }
        public static bool operator ==(ChessMove a, ChessMove b) { return a.Equals(b); }
        public static bool operator !=(ChessMove a, ChessMove b) { return !a.Equals(b); }
        public override string ToString() { return Uci; }
    }

    public enum GameStatus
    {
        InProgress, Checkmate, Stalemate, ThreefoldRepetition, FiftyMoveRule, InsufficientMaterial
    }

    /// <summary>Gespielter Zug mit allen Angaben, die Anzeige, Animation und Protokoll benoetigen.</summary>
    public sealed class MoveRecord
    {
        public ChessMove Move;
        public Piece Piece;
        public Piece Captured;
        public int CapturedSquare = Square.None;
        public bool IsCastle;
        public int RookFrom = Square.None;
        public int RookTo = Square.None;
        public bool IsEnPassant;
        public bool IsCheck;
        public bool IsMate;
        /// <summary>Anzahl der Halbzuege nach diesem Zug.</summary>
        public int Ply;
        public string San;
        public string FenBefore;
        public string FenAfter;
        public string Uci { get { return Move.Uci; } }
    }
}
