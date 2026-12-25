using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ChessMaster.ChessAI
{
    /// <summary>Startet die Engine als eigenen Prozess (Windows, Linux).</summary>
    public sealed class ProcessTransport : IUciTransport
    {
        private readonly Process _process;
        private readonly object _write = new object();
        private volatile bool _disposed;

        public event Action<string> LineReceived;
        public event Action<string> Failed;

        public ProcessTransport(string executable)
        {
            if (!File.Exists(executable)) throw new EngineException("Stockfish wurde nicht gefunden: " + executable);
            _process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    WorkingDirectory = Path.GetDirectoryName(executable),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };
            _process.OutputDataReceived += (s, e) =>
            {
                if (_disposed) return;
                if (e.Data != null) { var h = LineReceived; if (h != null) h(e.Data); }
                else { var f = Failed; if (f != null) f("Stockfish wurde unerwartet beendet."); }
            };
            try { _process.Start(); }
            catch (System.ComponentModel.Win32Exception e)
            {
                // Entpackte oder unter Windows erstellte Linux-Builds verlieren das Ausfuehrungsrecht.
                if (Path.DirectorySeparatorChar != '/') throw new EngineException("Stockfish konnte nicht starten: " + e.Message);
                try
                {
                    using (var chmod = Process.Start("/bin/chmod", "+x \"" + executable + "\"")) chmod.WaitForExit(2000);
                    _process.Start();
                }
                catch (System.ComponentModel.Win32Exception x) { throw new EngineException("Stockfish konnte nicht starten: " + x.Message); }
            }
            _process.BeginOutputReadLine();
        }

        public void Send(string line)
        {
            lock (_write)
            {
                try { _process.StandardInput.Write(line + "\n"); _process.StandardInput.Flush(); }
                catch (Exception e) when (e is IOException || e is InvalidOperationException || e is ObjectDisposedException)
                {
                    var f = Failed;
                    if (!_disposed && f != null) f("Stockfish antwortet nicht mehr.");
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (!_process.WaitForExit(200)) _process.Kill(); } catch (Exception) { }
            _process.Dispose();
        }
    }
}
