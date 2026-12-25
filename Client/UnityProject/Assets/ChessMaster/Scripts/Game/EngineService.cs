using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ChessMaster.ChessAI;
using ChessMaster.ChessCore;

namespace ChessMaster.Client
{
    /// <summary>Startet Stockfish bei Bedarf und nach einem Absturz neu.</summary>
    public sealed class EngineService : IDisposable
    {
        private UciEngine _engine;

        public UciEngine Engine { get { return _engine ?? (_engine = new UciEngine(Platform.CreateEngine())); } }
        public string Name { get { return _engine == null ? null : _engine.Name; } }

        public async Task<SearchResult> Search(string startFen, List<string> moves, EngineSettings settings)
        {
            try { return await Engine.SearchAsync(startFen, moves, settings); }
            catch (EngineException) { Reset(); throw; }
        }

        public async Task<GameAnalysis> Analyze(ChessGame game, EngineSettings settings, Action<int, int> progress)
        {
            try { return await GameAnalyzer.AnalyzeAsync(Engine, game, settings, progress); }
            catch (EngineException) { Reset(); throw; }
        }

        public void Cancel() { _engine?.CancelAll(); }
        public void NewGame() { _engine?.NewGame(); }
        private void Reset() { _engine?.Dispose(); _engine = null; }
        public void Dispose() { Reset(); }
    }
}
