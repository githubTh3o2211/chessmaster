using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChessMaster.Protocol;

namespace ChessMaster.GameServer
{
    /// <summary>Verbindet einen Server-WebSocket mit dem GameHub (ASP.NET Core und LAN-Host).</summary>
    public sealed class SocketChannel : IClientChannel
    {
        private const int MaxQueued = 256;
        private readonly WebSocket _socket;
        private readonly ConcurrentQueue<byte[]> _outgoing = new ConcurrentQueue<byte[]>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private volatile string _closeReason;
        private int _closing;

        public SocketChannel(WebSocket socket) { _socket = socket; }

        public void Send(string json)
        {
            if (_closing != 0) return;
            if (_outgoing.Count >= MaxQueued) { Close("slow"); return; } // Client liest nicht mehr
            _outgoing.Enqueue(Encoding.UTF8.GetBytes(json));
            _signal.Release();
        }

        public void Close(string reason)
        {
            if (Interlocked.Exchange(ref _closing, 1) != 0) return;
            _closeReason = reason ?? "closed";
            _signal.Release();
        }

        public async Task Run(GameHub hub, CancellationToken stop)
        {
            if (!hub.Connect(this))
            {
                await _socket.CloseAsync(WebSocketCloseStatus.EndpointUnavailable, ErrorCodes.ServerFull, stop).ConfigureAwait(false);
                return;
            }
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                var sender = SendLoop(cts.Token);
                try { await ReceiveLoop(hub, cts.Token).ConfigureAwait(false); }
                catch (Exception e) when (e is WebSocketException || e is IOException || e is OperationCanceledException || e is ObjectDisposedException) { }
                finally
                {
                    hub.Disconnect(this);
                    Close("closed");
                    // Dem Sender Zeit fuer die letzte Fehlermeldung und den Close-Frame geben.
                    cts.CancelAfter(2000);
                    await sender.ConfigureAwait(false);
                }
            }
        }

        private async Task SendLoop(CancellationToken token)
        {
            try
            {
                while (true)
                {
                    await _signal.WaitAsync(token).ConfigureAwait(false);
                    byte[] data;
                    while (_outgoing.TryDequeue(out data))
                        await _socket.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
                    if (_closeReason == null) continue;
                    if (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived)
                        await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, _closeReason, token).ConfigureAwait(false);
                    // Antwortet der Client nicht auf den Close-Frame, die Verbindung hart beenden.
                    await Task.Delay(1500, token).ConfigureAwait(false);
                    _socket.Abort();
                    return;
                }
            }
            catch (Exception e) when (e is WebSocketException || e is IOException || e is OperationCanceledException || e is ObjectDisposedException || e is InvalidOperationException) { }
        }

        private async Task ReceiveLoop(GameHub hub, CancellationToken token)
        {
            var buffer = new byte[ProtocolInfo.MaxClientMessageBytes];
            int length = 0;
            while (_socket.State == WebSocketState.Open)
            {
                var r = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), token).ConfigureAwait(false);
                if (r.MessageType != WebSocketMessageType.Text) return; // Close oder unerlaubte Binaerdaten
                length += r.Count;
                if (!r.EndOfMessage)
                {
                    if (length >= buffer.Length) { Close("tooLarge"); return; }
                    continue;
                }
                hub.Receive(this, Encoding.UTF8.GetString(buffer, 0, length));
                length = 0;
            }
        }
    }

    public static class PlayerNames
    {
        public const int MaxLength = 20;

        /// <summary>Entfernt Steuerzeichen und Formatierungszeichen und begrenzt die Laenge.</summary>
        public static string Clean(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in (name ?? "").Trim())
            {
                if (sb.Length >= MaxLength) break;
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-' || c == '.') sb.Append(c);
            }
            string result = sb.ToString().Trim();
            return result.Length == 0 ? "Gast" : result;
        }
    }
}
