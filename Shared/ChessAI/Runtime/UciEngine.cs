using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using ChessMaster.ChessCore;

namespace ChessMaster.ChessAI
{
    /// <summary>
    /// Zeilenweiser Kanal zu einer UCI-Engine. LineReceived darf auf einem beliebigen Thread ausgeloest werden.
    /// </summary>
    public interface IUciTransport : IDisposable
    {
        event Action<string> LineReceived;
        event Action<string> Failed;
        void Send(string line);
    }

    public sealed class EngineLine
    {
        public int Rank = 1;
        public int Depth;
        /// <summary>Bewertung in Centipawns aus Sicht der ziehenden Seite.</summary>
        public int ScoreCp;
        /// <summary>Matt in n Zuegen (negativ: wird mattgesetzt), sonst null.</summary>
        public int? MateIn;
        public List<string> Pv = new List<string>();
        public string Move { get { return Pv.Count > 0 ? Pv[0] : null; } }

        /// <summary>Vergleichbarer Wert, in dem Matt jede Materialbewertung uebertrifft.</summary>
        public int Value
        {
            get
            {
                if (!MateIn.HasValue) return Math.Max(-9000, Math.Min(9000, ScoreCp));
                return MateIn.Value > 0 ? 10000 - MateIn.Value : -10000 - MateIn.Value;
            }
        }
    }

    public sealed class SearchResult
    {
        public string BestMove;
        public List<EngineLine> Lines = new List<EngineLine>();
        public EngineLine Best { get { return Lines.Count > 0 ? Lines[0] : null; } }
    }

    public sealed class EngineException : Exception { public EngineException(string message) : base(message) { } }

    /// <summary>
    /// UCI-Client. Suchen werden nacheinander ausgefuehrt; eine neue Suche nach Cancel wartet auf das Ende der alten.
    /// Verwendet bewusst keine Timer oder ThreadPool-Aufrufe, damit die Klasse auch im Browser (ein Thread) laeuft.
    /// </summary>
    public sealed class UciEngine : IDisposable
    {
        private readonly IUciTransport _transport;
        private readonly object _sync = new object();
        private readonly Dictionary<string, string> _options = new Dictionary<string, string>();
        private readonly TaskCompletionSource<bool> _ready = NewTcs<bool>();
        private Task _queue;
        private TaskCompletionSource<SearchResult> _search;
        private SearchResult _collecting;
        private Action<EngineLine> _progress;
        private int _cancelGeneration;
        private bool _disposed;

        public string Name { get; private set; }

        public UciEngine(IUciTransport transport)
        {
            _transport = transport;
            _transport.LineReceived += OnLine;
            _transport.Failed += OnFailed;
            _queue = _ready.Task;
            Name = "UCI";
            _transport.Send("uci");
        }

        public Task Ready { get { return _ready.Task; } }

        private static TaskCompletionSource<T> NewTcs<T>() { return new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); }

        public void NewGame() { Enqueue(() => { _transport.Send("ucinewgame"); return Task.CompletedTask; }); }

        /// <summary>Bricht die laufende und alle bereits wartenden Suchen ab (deren Aufgaben enden mit OperationCanceledException).</summary>
        public void CancelAll()
        {
            lock (_sync)
            {
                _cancelGeneration++;
                if (_search != null) _transport.Send("stop");
            }
        }

        public Task<SearchResult> SearchAsync(string startFen, IReadOnlyList<string> moves, EngineSettings settings, Action<EngineLine> progress = null)
        {
            int generation;
            lock (_sync) generation = _cancelGeneration;
            var outer = NewTcs<SearchResult>();
            Enqueue(async () =>
            {
                try
                {
                    var inner = NewTcs<SearchResult>();
                    lock (_sync)
                    {
                        if (generation != _cancelGeneration) { outer.TrySetCanceled(); return; }
                        SetOption("Skill Level", settings.SkillLevel.ToString(CultureInfo.InvariantCulture));
                        SetOption("MultiPV", Math.Max(1, settings.MultiPv).ToString(CultureInfo.InvariantCulture));
                        _collecting = new SearchResult();
                        _progress = progress;
                        _search = inner;
                        _transport.Send(PositionCommand(startFen, moves));
                        _transport.Send(GoCommand(settings));
                    }
                    var result = await inner.Task;
                    bool cancelled;
                    lock (_sync) cancelled = generation != _cancelGeneration;
                    if (cancelled) outer.TrySetCanceled(); else outer.TrySetResult(result);
                }
                catch (Exception e) { outer.TrySetException(e); }
            });
            return outer.Task;
        }

        private void Enqueue(Func<Task> work)
        {
            lock (_sync) _queue = Chain(_queue, work);
        }

        private static async Task Chain(Task previous, Func<Task> work)
        {
            // Ein Fehler der Engine wird von der jeweiligen Suche gemeldet; die Kette laeuft weiter.
            try { await previous; } catch (Exception) { }
            await work();
        }

        private void SetOption(string name, string value)
        {
            string current;
            if (_options.TryGetValue(name, out current) && current == value) return;
            _options[name] = value;
            _transport.Send("setoption name " + name + " value " + value);
        }

        internal static string PositionCommand(string startFen, IReadOnlyList<string> moves)
        {
            var sb = new StringBuilder("position ");
            sb.Append(string.IsNullOrEmpty(startFen) || startFen == Position.StartFen ? "startpos" : "fen " + startFen);
            if (moves != null && moves.Count > 0)
            {
                sb.Append(" moves");
                foreach (string m in moves) sb.Append(' ').Append(m);
            }
            return sb.ToString();
        }

        internal static string GoCommand(EngineSettings s)
        {
            var sb = new StringBuilder("go");
            if (s.Depth > 0) sb.Append(" depth ").Append(s.Depth);
            if (s.Nodes > 0) sb.Append(" nodes ").Append(s.Nodes);
            if (s.MoveTimeMs > 0 || (s.Depth <= 0 && s.Nodes <= 0)) sb.Append(" movetime ").Append(Math.Max(10, s.MoveTimeMs));
            return sb.ToString();
        }

        private void OnLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (line.StartsWith("info ", StringComparison.Ordinal))
            {
                EngineLine info;
                if (!TryParseInfo(line, out info)) return;
                Action<EngineLine> progress;
                lock (_sync)
                {
                    if (_collecting == null) return;
                    while (_collecting.Lines.Count < info.Rank) _collecting.Lines.Add(null);
                    _collecting.Lines[info.Rank - 1] = info;
                    progress = _progress;
                }
                if (progress != null) progress(info);
            }
            else if (line.StartsWith("bestmove", StringComparison.Ordinal))
            {
                TaskCompletionSource<SearchResult> done;
                SearchResult result;
                lock (_sync)
                {
                    done = _search; result = _collecting;
                    _search = null; _collecting = null; _progress = null;
                }
                if (done == null) return;
                var parts = line.Split(' ');
                result.BestMove = parts.Length > 1 && parts[1] != "(none)" ? parts[1] : null;
                result.Lines.RemoveAll(l => l == null);
                done.TrySetResult(result);
            }
            else if (line.StartsWith("id name ", StringComparison.Ordinal)) Name = line.Substring(8);
            else if (line == "uciok") _transport.Send("isready");
            else if (line == "readyok") _ready.TrySetResult(true);
        }

        internal static bool TryParseInfo(string line, out EngineLine info)
        {
            info = null;
            var t = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var result = new EngineLine();
            bool score = false;
            for (int i = 1; i < t.Length; i++)
            {
                int n;
                switch (t[i])
                {
                    case "string": return false;
                    case "lowerbound": case "upperbound": return false; // unfertige Zwischenwerte
                    case "depth": if (i + 1 < t.Length && int.TryParse(t[++i], out n)) result.Depth = n; break;
                    case "multipv": if (i + 1 < t.Length && int.TryParse(t[++i], out n)) result.Rank = Math.Max(1, n); break;
                    case "score":
                        if (i + 2 >= t.Length || !int.TryParse(t[i + 2], out n)) return false;
                        if (t[i + 1] == "cp") result.ScoreCp = n; else if (t[i + 1] == "mate") result.MateIn = n; else return false;
                        score = true;
                        i += 2;
                        break;
                    case "pv":
                        for (i++; i < t.Length; i++) result.Pv.Add(t[i]);
                        break;
                }
            }
            if (!score || result.Pv.Count == 0) return false;
            info = result;
            return true;
        }

        private void OnFailed(string message)
        {
            TaskCompletionSource<SearchResult> done;
            lock (_sync) { done = _search; _search = null; _collecting = null; }
            var error = new EngineException(message);
            _ready.TrySetException(error);
            if (done != null) done.TrySetException(error);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _transport.LineReceived -= OnLine;
            _transport.Failed -= OnFailed;
            try { _transport.Send("quit"); } catch (Exception) { }
            OnFailed("Engine beendet.");
            _transport.Dispose();
        }
    }

    /// <summary>Waehlt aus dem Suchergebnis den Zug entsprechend der Spielstaerke.</summary>
    public static class MoveSelector
    {
        public static string Choose(SearchResult result, EngineSettings s, Random random)
        {
            if (result == null || result.BestMove == null) return null;
            if (result.Lines.Count < 2) return result.BestMove;
            int best = result.Lines[0].Value;

            if (s.BlunderChance > 0 && random.NextDouble() < s.BlunderChance)
            {
                var worse = result.Lines.FindAll(l => best - l.Value > s.VariationCp && best - l.Value <= s.BlunderMaxCp);
                if (worse.Count > 0) return worse[random.Next(worse.Count)].Move;
            }
            if (s.VariationCp > 0 && !result.Lines[0].MateIn.HasValue)
            {
                var equal = result.Lines.FindAll(l => best - l.Value <= s.VariationCp);
                if (equal.Count > 1) return equal[random.Next(equal.Count)].Move;
                return equal[0].Move;
            }
            // Bei erzwungenem Matt oder ohne Variation entscheidet die Engine (inklusive Skill Level).
            return result.Lines[0].MateIn > 0 ? result.Lines[0].Move : result.BestMove;
        }
    }
}
