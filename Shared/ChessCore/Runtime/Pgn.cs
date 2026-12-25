using System;
using System.Collections.Generic;
using System.Text;

namespace ChessMaster.ChessCore
{
    public sealed class PgnGame
    {
        public readonly Dictionary<string, string> Tags = new Dictionary<string, string>(StringComparer.Ordinal);
        public ChessGame Game;
        public string Result = "*";
        public string Tag(string name, string fallback = "?") { string v; return Tags.TryGetValue(name, out v) ? v : fallback; }
    }

    public static class Pgn
    {
        private static readonly string[] SevenTags = { "Event", "Site", "Date", "Round", "White", "Black", "Result" };

        public static string Write(ChessGame game, IDictionary<string, string> tags = null, string result = null)
        {
            result = result ?? game.Result;
            var sb = new StringBuilder();
            foreach (string name in SevenTags)
            {
                string value = null;
                if (name == "Result") value = result;
                else if (tags != null) tags.TryGetValue(name, out value);
                AppendTag(sb, name, value ?? (name == "Date" ? "????.??.??" : "?"));
            }
            if (tags != null)
                foreach (var t in tags)
                    if (Array.IndexOf(SevenTags, t.Key) < 0 && t.Key != "SetUp" && t.Key != "FEN") AppendTag(sb, t.Key, t.Value);
            if (!game.IsStandardStart) { AppendTag(sb, "SetUp", "1"); AppendTag(sb, "FEN", game.StartFen); }
            sb.Append('\n');

            int line = 0;
            for (int i = 0; i < game.History.Count; i++)
            {
                var r = game.History[i];
                var before = r.FenBefore.Split(' ');
                if (before[1] == "w") Append(sb, before[5] + ".", ref line);
                else if (i == 0) Append(sb, before[5] + "...", ref line);
                Append(sb, r.San, ref line);
            }
            Append(sb, result, ref line);
            return sb.Append('\n').ToString();
        }

        private static void Append(StringBuilder sb, string token, ref int line)
        {
            if (line > 0 && line + 1 + token.Length > 80) { sb.Append('\n'); line = 0; }
            else if (line > 0) { sb.Append(' '); line++; }
            sb.Append(token);
            line += token.Length;
        }

        private static void AppendTag(StringBuilder sb, string name, string value)
        {
            value = (value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\\", "\\\\").Replace("\"", "\\\"");
            sb.Append('[').Append(name).Append(" \"").Append(value).Append("\"]\n");
        }

        /// <summary>Liest die erste Partie. Kommentare, Varianten und NAGs werden uebersprungen.</summary>
        public static PgnGame Read(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("PGN ist leer.");
            var pgn = new PgnGame();
            int i = 0;
            if (text[0] == '\uFEFF') i++;
            while (true)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length || text[i] != '[') break;
                int nameStart = ++i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '"') i++;
                string name = text.Substring(nameStart, i - nameStart);
                while (i < text.Length && text[i] != '"') i++;
                i++;
                var value = new StringBuilder();
                while (i < text.Length && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < text.Length) i++;
                    value.Append(text[i++]);
                }
                while (i < text.Length && text[i] != ']') i++;
                if (i >= text.Length) throw new FormatException("PGN-Tag ist nicht abgeschlossen.");
                i++;
                pgn.Tags[name] = value.ToString();
            }

            string fen;
            pgn.Game = new ChessGame(pgn.Tags.TryGetValue("FEN", out fen) ? fen : null);
            int depth = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '{') { while (i < text.Length && text[i] != '}') i++; i++; continue; }
                if (c == ';') { while (i < text.Length && text[i] != '\n') i++; continue; }
                if (c == '(') { depth++; i++; continue; }
                if (c == ')') { depth--; i++; continue; }
                if (c == '[' && depth == 0) break; // naechste Partie
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && "{}();[".IndexOf(text[i]) < 0) i++;
                if (i == start) { i++; continue; }
                if (depth > 0) continue;
                string token = text.Substring(start, i - start);
                if (token[0] == '$') continue;
                if (token == "1-0" || token == "0-1" || token == "1/2-1/2" || token == "*") { pgn.Result = token; return pgn; }
                int p = 0;
                while (p < token.Length && char.IsDigit(token[p])) p++;
                if (p == token.Length) continue;
                if (p > 0 && token[p] == '.') { while (p < token.Length && token[p] == '.') p++; token = token.Substring(p); }
                else if (token[0] == '.') token = token.TrimStart('.');
                if (token.Length == 0 || token.Trim('!', '?').Length == 0) continue;
                MoveRecord r;
                if (!pgn.Game.TryMoveSan(token, out r)) throw new FormatException("Ungueltiger Zug in PGN: " + token);
            }
            if (pgn.Tags.ContainsKey("Result")) pgn.Result = pgn.Tags["Result"];
            else pgn.Result = pgn.Game.Result;
            return pgn;
        }
    }
}
