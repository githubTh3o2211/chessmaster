using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChessMaster.GameServer;
using ChessMaster.Protocol;

namespace ChessMaster.Lan
{
    /// <summary>
    /// Eingebetteter Spielserver fuer LAN-Partien. Nutzt denselben GameHub wie der Internet-Dienst,
    /// auch der Gastgeber selbst spielt ueber eine normale Client-Verbindung.
    /// </summary>
    public sealed class LanHost : IDisposable
    {
        private const int MaxConnections = 16;
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Timer _tick;
        private readonly GameHub _hub;
        private LanAdvertiser _advertiser;
        private int _ticking;

        public int Port { get; private set; }
        public string LocalUrl { get { return "ws://127.0.0.1:" + Port + ProtocolInfo.WebSocketPath; } }
        public GameHub Hub { get { return _hub; } }

        public LanHost(string serverName, int port = ProtocolInfo.DefaultLanPort, SessionOptions session = null)
        {
            var clock = Stopwatch.StartNew();
            _hub = new GameHub(new HubOptions
            {
                ServerName = serverName, AllowOpenRooms = true, MaxConnections = MaxConnections,
                Session = session ?? new SessionOptions { FirstMoveTimeoutSeconds = 0, ReconnectGraceSeconds = 120 }
            }, new LanBackend(), () => clock.ElapsedMilliseconds);
            _listener = Listen(port);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _tick = new Timer(_ =>
            {
                if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
                try { _hub.Tick(); } finally { Interlocked.Exchange(ref _ticking, 0); }
            }, null, 100, 100);
            Task.Run(AcceptLoop);
        }

        private static TcpListener Listen(int port)
        {
            var l = new TcpListener(IPAddress.Any, port);
            try { l.Start(); return l; }
            catch (SocketException) when (port != 0) { l = new TcpListener(IPAddress.Any, 0); l.Start(); return l; } // Port belegt
        }

        /// <summary>Adressen, unter denen Mitspieler direkt beitreten koennen.</summary>
        public List<string> Addresses
        {
            get
            {
                var list = new List<string>();
                foreach (var ip in MulticastChannel.LocalAddresses(false)) list.Add(ip + ":" + Port);
                return list;
            }
        }

        public void Advertise(string hostName, TimeControl tc, bool isPrivate)
        {
            StopAdvertising();
            _advertiser = new LanAdvertiser(hostName, Port, new Dictionary<string, string>
            {
                { "v", ProtocolInfo.Version.ToString() }, { "name", hostName }, { "tc", tc.Key }, { "private", isPrivate ? "1" : "0" }
            });
        }

        public void StopAdvertising() { _advertiser?.Dispose(); _advertiser = null; }

        private async Task AcceptLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (Exception e) when (e is ObjectDisposedException || e is SocketException || e is InvalidOperationException)
                {
                    if (_cts.IsCancellationRequested) return;
                    await Task.Delay(100).ConfigureAwait(false);
                    continue;
                }
                var ignored = Task.Run(() => Serve(client));
            }
        }

        private async Task Serve(TcpClient tcp)
        {
            using (tcp)
            {
                try
                {
                    tcp.NoDelay = true;
                    var stream = tcp.GetStream();
                    if (!await Handshake(tcp, stream).ConfigureAwait(false)) return;
                    using (var ws = WebSocket.CreateFromStream(stream, true, null, TimeSpan.FromSeconds(20)))
                        await new SocketChannel(ws).Run(_hub, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is WebSocketException || e is OperationCanceledException || e is ObjectDisposedException) { }
            }
        }

        /// <summary>Minimaler HTTP-Upgrade nach RFC 6455, Abschnitt 4.2.</summary>
        private static async Task<bool> Handshake(TcpClient tcp, NetworkStream stream)
        {
            var buffer = new byte[8192];
            int length = 0, end = -1;
            using (var timer = new Timer(_ => tcp.Close(), null, 5000, Timeout.Infinite))
            {
                while (end < 0)
                {
                    if (length == buffer.Length) return false;
                    int n = await stream.ReadAsync(buffer, length, buffer.Length - length).ConfigureAwait(false);
                    if (n == 0) return false;
                    length += n;
                    for (int i = 3; i < length; i++)
                        if (buffer[i] == '\n' && buffer[i - 1] == '\r' && buffer[i - 2] == '\n' && buffer[i - 3] == '\r') { end = i + 1; break; }
                }
            }
            var lines = Encoding.ASCII.GetString(buffer, 0, end).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            var request = lines[0].Split(' ');
            string key = null, upgrade = null, version = null;
            foreach (string line in lines)
            {
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string value = line.Substring(c + 1).Trim();
                switch (line.Substring(0, c).ToLowerInvariant())
                {
                    case "sec-websocket-key": key = value; break;
                    case "sec-websocket-version": version = value; break;
                    case "upgrade": upgrade = value; break;
                }
            }
            bool ok = request.Length >= 2 && request[0] == "GET" && request[1].Split('?')[0] == ProtocolInfo.WebSocketPath
                && key != null && version == "13" && string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase);
            string response;
            if (!ok) response = "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            else
            {
                string accept;
                using (var sha = SHA1.Create()) accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
            }
            var bytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            return ok;
        }

        public void Dispose()
        {
            StopAdvertising();
            _cts.Cancel();
            _listener.Stop();
            _tick.Dispose();
        }

        /// <summary>Ohne Konten: Die Identitaet ist der Hash eines geheimen, lokal gespeicherten Geraeteschluessels.</summary>
        private sealed class LanBackend : IHubBackend
        {
            public Task<PlayerInfo> AuthenticateAsync(Hello hello)
            {
                if (hello.Token == null || hello.Token.Length < 16 || hello.Token.Length > 128) return Task.FromResult<PlayerInfo>(null);
                string id;
                using (var sha = SHA256.Create())
                    id = "lan-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(hello.Token)), 0, 8).Replace("-", "").ToLowerInvariant();
                return Task.FromResult(new PlayerInfo { Id = id, Name = PlayerNames.Clean(hello.Name), IsGuest = true });
            }
            public bool SupportsQueue { get { return false; } }
            public int RatingOf(PlayerInfo player, TimeControl tc) { return player.Rating; }
            public void QueueJoin(PlayerInfo player, TimeControl tc, bool rated) { }
            public void QueueLeave(string playerId) { }
            public void PresenceChanged(string playerId, bool online) { }
            public void GameChanged(GameSession session) { }
            public void GameFinished(GameSession session) { }
        }
    }
}
