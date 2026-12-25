using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ChessMaster.ChessCore;

namespace ChessMaster.ChessAI
{
    public enum MoveQuality { Best, Good, Inaccuracy, Mistake, Blunder }

    public sealed class MoveAnalysis
    {
        public MoveRecord Move;
        /// <summary>Bewertung nach dem Zug aus Sicht von Weiss (Centipawns, Matt als +-10000).</summary>
        public int EvalWhite;
        public int? MateWhite;
        public int LossCp;
        public MoveQuality Quality;
        public string BestUci;
        public string BestSan;
        public string Explanation;
    }

    public sealed class GameAnalysis
    {
        public List<MoveAnalysis> Moves = new List<MoveAnalysis>();
        public double WhiteAccuracy = 100, BlackAccuracy = 100;
    }

    /// <summary>Bewertet jede Stellung einer Partie und erklaert einfache taktische Fehler.</summary>
    public static class GameAnalyzer
    {
        public static async Task<GameAnalysis> AnalyzeAsync(UciEngine engine, ChessGame source, EngineSettings settings, Action<int, int> progress = null)
        {
            var moves = source.UciMoves();
            var analysis = new GameAnalysis();
            var game = new ChessGame(source.StartFen);
            EngineLine before = await Evaluate(engine, game, settings);
            for (int i = 0; i < moves.Count; i++)
            {
                var mover = game.SideToMove;
                string bestUci = before == null ? null : before.Move;
                string bestSan = SanOf(game, bestUci);
                MoveRecord record;
                if (!game.TryMove(moves[i], out record)) throw new InvalidOperationException("Partie enthaelt einen illegalen Zug.");
                EngineLine after = await Evaluate(engine, game, settings);

                int valueBefore = before == null ? 0 : before.Value;
                int valueAfter = after == null ? TerminalValue(game) : -after.Value;
                var a = new MoveAnalysis { Move = record, BestUci = bestUci, BestSan = bestSan };
                a.LossCp = record.Uci == bestUci ? 0 : Math.Max(0, valueBefore - valueAfter);
                a.EvalWhite = mover == Side.White ? valueAfter : -valueAfter;
                if (after != null && after.MateIn.HasValue) a.MateWhite = game.SideToMove == Side.White ? after.MateIn : -after.MateIn;
                a.Quality = Classify(valueBefore, valueAfter, record.Uci == bestUci);
                if (a.Quality >= MoveQuality.Inaccuracy) a.Explanation = Explain(record, before, after, bestSan, a.Quality);
                analysis.Moves.Add(a);
                before = after;
                if (progress != null) progress(i + 1, moves.Count);
            }
            analysis.WhiteAccuracy = Accuracy(analysis.Moves, Side.White);
            analysis.BlackAccuracy = Accuracy(analysis.Moves, Side.Black);
            return analysis;
        }

        private static async Task<EngineLine> Evaluate(UciEngine engine, ChessGame game, EngineSettings settings)
        {
            if (game.IsOver) return null;
            return (await engine.SearchAsync(game.StartFen, game.UciMoves(), settings)).Best;
        }

        private static int TerminalValue(ChessGame game) { return game.Status == GameStatus.Checkmate ? 10000 : 0; }

        private static string SanOf(ChessGame game, string uci)
        {
            MoveRecord r;
            if (uci == null || !game.TryMove(uci, out r)) return null;
            game.Undo();
            return r.San;
        }

        /// <summary>Gewinnerwartung in Prozent (logistisches Modell, wie es auch Lichess verwendet).</summary>
        public static double WinPercent(int value) { return 50 + 50 * (2 / (1 + Math.Exp(-0.00368208 * Math.Max(-1500, Math.Min(1500, value)))) - 1); }

        public static MoveQuality Classify(int before, int after, bool isBest)
        {
            if (isBest) return MoveQuality.Best;
            double drop = WinPercent(before) - WinPercent(after);
            if (drop >= 20) return MoveQuality.Blunder;
            if (drop >= 10) return MoveQuality.Mistake;
            if (drop >= 5) return MoveQuality.Inaccuracy;
            return MoveQuality.Good;
        }

        private static double Accuracy(List<MoveAnalysis> moves, Side side)
        {
            double sum = 0;
            int n = 0;
            int previous = 0;
            foreach (var m in moves)
            {
                int sign = m.Move.Piece.Side == Side.White ? 1 : -1;
                if (m.Move.Piece.Side == side)
                {
                    double drop = m.Quality == MoveQuality.Best ? 0 : Math.Max(0, WinPercent(sign * previous) - WinPercent(sign * m.EvalWhite));
                    sum += Math.Max(0, Math.Min(100, 103.1668 * Math.Exp(-0.04354 * drop) - 3.1669));
                    n++;
                }
                previous = m.EvalWhite;
            }
            return n == 0 ? 100 : Math.Round(sum / n, 1);
        }

        private static readonly string[] Accusative = { "", "den Bauern", "den Springer", "den Läufer", "den Turm", "die Dame", "den König" };
        private static readonly string[] Nominative = { "", "Der Bauer", "Der Springer", "Der Läufer", "Der Turm", "Die Dame", "Der König" };
        private static readonly int[] Values = { 0, 1, 3, 3, 5, 9, 100 };

        /// <summary>Leitet aus den Hauptvarianten eine kurze, belegbare Begruendung ab.</summary>
        public static string Explain(MoveRecord move, EngineLine before, EngineLine after, string bestSan, MoveQuality quality)
        {
            string better = bestSan == null ? "" : " Besser war " + bestSan + ".";
            if (after != null && after.MateIn > 0)
                return (after.MateIn == 1 ? "Erlaubt Matt im nächsten Zug." : "Erlaubt ein erzwungenes Matt in " + after.MateIn + " Zügen.") + better;
            if (before != null && before.MateIn > 0)
                return "Verpasst ein erzwungenes Matt" + (before.MateIn > 1 ? " in " + before.MateIn + " Zügen" : "") + "." + better;

            if (after != null && after.Pv.Count > 0)
            {
                var game = new ChessGame(move.FenAfter);
                MoveRecord reply;
                if (game.TryMove(after.Pv[0], out reply))
                {
                    var opponent = reply.Piece.Side;
                    if (!reply.Captured.IsEmpty)
                    {
                        int gain = Values[(int)reply.Captured.Kind];
                        bool recapture = after.Pv.Count > 1 && RecapturesOn(game, after.Pv[1], reply.Move.To);
                        int net = gain - (recapture ? Values[(int)reply.Piece.Kind] : 0) - Values[(int)move.Captured.Kind];
                        if (net >= 1 && !recapture)
                            return (reply.CapturedSquare == move.Move.To
                                ? Nominative[(int)reply.Captured.Kind] + " steht auf " + Square.Name(reply.CapturedSquare) + " ungedeckt (" + reply.San + ")."
                                : "Lässt " + Accusative[(int)reply.Captured.Kind] + " auf " + Square.Name(reply.CapturedSquare) + " hängen (" + reply.San + ").") + better;
                        if (net >= 1) return reply.San + " gewinnt Material." + better;
                    }
                    var targets = ForkTargets(game, reply.Move.To, opponent);
                    if (targets.Count >= 2)
                        return "Erlaubt eine Gabel: " + reply.San + " greift " + Accusative[(int)targets[0]] + " und " + Accusative[(int)targets[1]] + " zugleich an." + better;
                }
            }
            if (before != null && before.Pv.Count > 0)
            {
                var game = new ChessGame(move.FenBefore);
                MoveRecord best;
                if (game.TryMove(before.Pv[0], out best) && !best.Captured.IsEmpty && move.Captured.IsEmpty
                    && (before.Pv.Count < 2 || !RecapturesOn(game, before.Pv[1], best.Move.To)))
                    return "Verpasst den Gewinn von Material: " + best.San + " schlägt " + Accusative[(int)best.Captured.Kind] + ".";
            }
            switch (quality)
            {
                case MoveQuality.Blunder: return "Verschlechtert die Stellung entscheidend." + better;
                case MoveQuality.Mistake: return "Gibt deutlichen Vorteil ab." + better;
                default: return "Etwas ungenau." + better;
            }
        }

        private static bool RecapturesOn(ChessGame game, string uci, int square)
        {
            ChessMove m;
            return ChessMove.TryParseUci(uci, out m) && m.To == square && !game[square].IsEmpty;
        }

        private static List<PieceKind> ForkTargets(ChessGame game, int from, Side attacker)
        {
            var attackerKind = game[from].Kind;
            var list = new List<PieceKind>();
            for (int sq = 0; sq < 64; sq++)
            {
                var p = game[sq];
                if (p.IsEmpty || p.Side == attacker || p.Kind == PieceKind.Pawn) continue;
                bool valuable = Values[(int)p.Kind] > Values[(int)attackerKind]
                    || (p.Kind != PieceKind.King && game.Position.AttackersOf(sq, p.Side).Count == 0);
                if (valuable && game.Position.AttackersOf(sq, attacker).Contains(from)) list.Add(p.Kind);
            }
            list.Sort((a, b) => Values[(int)b].CompareTo(Values[(int)a]));
            return list;
        }
    }
}
