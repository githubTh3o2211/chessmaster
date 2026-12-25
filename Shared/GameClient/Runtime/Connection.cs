using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChessMaster.Protocol;

namespace ChessMaster.GameClient
{
    /// <summary>WebSocket-Transport. Ereignisse duerfen auf beliebigen Threads eintreffen.</summary>
    public interface ISocketTransport : IDisposable
    {
        event Action Opened;
        event Action<string> MessageReceived;
        event Action<string> Closed;
        void Connect(string url);
        void Send(string text);
    }

    /// <summary>Transport fuer Windows, Linux und Server-Tests (System.Net.WebSockets).</summary>
    public sealed class DotNetSocketTransport : ISocketTransport
    {
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ConcurrentQueue<string> _outgoing = new ConcurrentQueue<string>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private int _closed;

        public event Action Opened;
        public event Action<string> MessageReceived;
        public event Action<string> Closed;

        public void Connect(string url) { Task.Run(() => Run(url)); }

        public void Send(string text)
        {
            if (_closed != 0) return;
            _outgoing.Enqueue(text);
            _signal.Release();
        }

        private async Task Run(string url)
        {
            string reason = "closed";
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
                {
                    timeout.CancelAfter(8000);
                    await _socket.ConnectAsync(new Uri(url), timeout.Token).ConfigureAwait(false);
                }
                Opened?.Invoke();
                var sender = SendLoop();
                await ReceiveLoop().ConfigureAwait(false);
                reason = _socket.CloseStatusDescription ?? "closed";
                _cts.Cancel();
                await sender.ConfigureAwait(false);
            }
            catch (Exception e) { reason = _socket.CloseStatusDescription ?? e.GetType().Name; }
            RaiseClosed(reason);
        }

        private async Task SendLoop()
        {
            try
            {
                while (true)
                {
                    await _signal.WaitAsync(_cts.Token).ConfigureAwait(false);
                    string text;
                    if (!_outgoing.TryDequeue(out text)) continue;
                    await _socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, _cts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception) { /* Das Ende der Verbindung meldet die Empfangsschleife. */ }
        }

        private async Task ReceiveLoop()
        {
            var buffer = new byte[8192];
            using (var ms = new MemoryStream())
            {
                while (_socket.State == WebSocketState.Open)
                {
                    var r = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buffer, 0, r.Count);
                    if (ms.Length > ProtocolInfo.MaxServerMessageBytes) return;
                    if (!r.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    ms.SetLength(0);
                    MessageReceived?.Invoke(text);
                }
            }
        }

        private void RaiseClosed(string reason)
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0) Closed?.Invoke(reason);
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _closed, 1);
            _cts.Cancel();
            try { _socket.Abort(); } catch (Exception) { }
            _socket.Dispose();
        }
    }

    public enum ConnectionState { Offline, Connecting, Online, Reconnecting }

    /// <summary>
    /// Verbindung mit Anmeldung, Heartbeat und automatischer Wiederverbindung.
    /// Update muss regelmaessig vom Haupt-Thread aufgerufen werden; dort werden auch alle Ereignisse ausgeloest.
    /// </summary>
    public sealed class ServerConnection : IDisposable
    {
        private const long PingIntervalMs = 8000, SilenceLimitMs = 25000, ConnectLimitMs = 12000, GiveUpMs = 5 * 60000;

        private readonly Func<ISocketTransport> _factory;
        private readonly ConcurrentQueue<Action> _events = new ConcurrentQueue<Action>();
        private ISocketTransport _socket;
        private string _url, _name;
        private Func<string> _token;
        private bool _hadSession, _opened;
        private long _now, _attemptAt, _retryAt, _lostAt, _lastPing, _lastReceived;
        private int _retries;

        public ServerConnection(Func<ISocketTransport> factory) { _factory = factory; }

        public ConnectionState State { get; private set; }
        public PlayerInfo Me { get; private set; }
        public string ServerName { get; private set; }
        public int LatencyMs { get; private set; }

        public event Action<Message> Received;
        public event Action<ConnectionState> StateChanged;
        /// <summary>Endgueltig getrennt; der Parameter ist ein Fehlercode oder null bei eigenem Trennen.</summary>
        public event Action<string> Ended;

        public void Connect(string url, Func<string> token, string name)
        {
            Close();
            _url = url; _token = token; _name = name;
            _hadSession = false; _retries = 0; _lostAt = -1;
            Open(ConnectionState.Connecting);
        }

        public void Disconnect() { if (State != ConnectionState.Offline) End(null); }

        public void Send(Message message) { if (_socket != null && _opened) _socket.Send(MessageCodec.Encode(message)); }

        private void Open(ConnectionState state)
        {
            _attemptAt = -1; _opened = false;
            var socket = _factory();
            _socket = socket;
            socket.Opened += () => _events.Enqueue(() =>
            {
                if (_socket != socket) return;
                _opened = true;
                Send(new Hello { Token = _token(), Name = _name });
            });
            socket.MessageReceived += text => _events.Enqueue(() => { if (_socket == socket) OnMessage(text); });
            socket.Closed += reason => _events.Enqueue(() => { if (_socket == socket) OnClosed(reason); });
            SetState(state);
            socket.Connect(_url);
        }

        public void Update(long nowMs)
        {
            _now = nowMs;
            if (_attemptAt < 0) _attemptAt = nowMs;
            Action e;
            while (_events.TryDequeue(out e)) e();
            if (State == ConnectionState.Offline) return;
            if (State == ConnectionState.Online)
            {
                if (nowMs - _lastPing >= PingIntervalMs) { _lastPing = nowMs; Send(new Ping { ClientTime = nowMs }); }
                if (nowMs - _lastReceived > SilenceLimitMs) OnClosed("timeout");
                return;
            }
            if (_socket != null && nowMs - _attemptAt > ConnectLimitMs) { OnClosed("timeout"); return; }
            if (_socket == null && State == ConnectionState.Reconnecting && nowMs >= _retryAt) Open(ConnectionState.Reconnecting);
        }

        private void OnMessage(string text)
        {
            Message message;
            if (!MessageCodec.TryDecode(text, out message)) return;
            _lastReceived = _now;
            var pong = message as Pong;
            if (pong != null) { LatencyMs = (int)Math.Max(0, _now - pong.ClientTime); return; }
            var welcome = message as Welcome;
            if (welcome != null)
            {
                Me = welcome.You; ServerName = welcome.ServerName;
                _hadSession = true; _retries = 0; _lostAt = -1; _lastPing = _now;
                SetState(ConnectionState.Online);
            }
            var error = message as ErrorMessage;
            Received?.Invoke(message);
            if (error != null && (error.Code == ErrorCodes.Unauthorized || error.Code == ErrorCodes.Version
                || error.Code == ErrorCodes.Superseded || error.Code == ErrorCodes.RateLimited && State != ConnectionState.Online))
                End(error.Code);
        }

        private void OnClosed(string reason)
        {
            Close();
            if (!_hadSession) { End("unreachable"); return; }
            if (_lostAt < 0) _lostAt = _now;
            if (_now - _lostAt > GiveUpMs) { End("unreachable"); return; }
            _retryAt = _now + Math.Min(8000, 500L << Math.Min(_retries++, 4));
            SetState(ConnectionState.Reconnecting);
        }

        private void End(string code)
        {
            Close();
            SetState(ConnectionState.Offline);
            Ended?.Invoke(code);
        }

        private void SetState(ConnectionState state)
        {
            if (State == state) return;
            State = state;
            StateChanged?.Invoke(state);
        }

        private void Close()
        {
            var s = _socket;
            _socket = null; _opened = false;
            s?.Dispose();
        }

        public void Dispose() { Close(); State = ConnectionState.Offline; }
    }
}
