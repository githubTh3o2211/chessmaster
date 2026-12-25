using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using ChessMaster.Protocol;

namespace ChessMaster.Lan
{
    /// <summary>Gemeinsamer Multicast-Zugang (224.0.0.251:5353) ueber alle aktiven IPv4-Schnittstellen.</summary>
    internal sealed class MulticastChannel : IDisposable
    {
        private static readonly IPEndPoint Group = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
        private readonly Socket _receive;
        private readonly List<KeyValuePair<IPAddress, Socket>> _senders = new List<KeyValuePair<IPAddress, Socket>>();
        private readonly Action<DnsMessage, IPEndPoint> _handler;
        private volatile bool _disposed;

        public MulticastChannel(Action<DnsMessage, IPEndPoint> handler)
        {
            _handler = handler;
            _receive = NewSocket();
            try { _receive.Bind(new IPEndPoint(IPAddress.Any, 5353)); }
            catch (SocketException) { _receive.Bind(new IPEndPoint(IPAddress.Any, 0)); } // Port belegt: Antworten kommen dann per Unicast
            foreach (var ip in LocalAddresses(true))
            {
                try
                {
                    _receive.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group.Address, ip));
                    var s = NewSocket();
                    // Vom mDNS-Port senden, damit fremde Responder per Multicast antworten.
                    s.Bind(new IPEndPoint(ip, ((IPEndPoint)_receive.LocalEndPoint).Port));
                    s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                    s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                    s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, true);
                    _senders.Add(new KeyValuePair<IPAddress, Socket>(ip, s));
                }
                catch (SocketException) { /* Schnittstelle ohne Multicast */ }
            }
            new Thread(ReceiveLoop) { IsBackground = true, Name = "mDNS" }.Start();
        }

        private static Socket NewSocket()
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.ExclusiveAddressUse = false;
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            return s;
        }

        /// <summary>IPv4-Adressen aktiver Schnittstellen; solche mit Gateway zuerst.</summary>
        public static List<IPAddress> LocalAddresses(bool includeLoopback)
        {
            var preferred = new List<IPAddress>();
            var others = new List<IPAddress>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback && !includeLoopback) continue;
                    var props = nic.GetIPProperties();
                    bool gateway = false;
                    try { foreach (var g in props.GatewayAddresses) if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gateway = true; }
                    catch (Exception) { /* auf manchen Plattformen nicht verfuegbar */ }
                    foreach (var a in props.UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork) (gateway ? preferred : others).Add(a.Address);
                }
            }
            catch (Exception e) when (e is NetworkInformationException || e is NotImplementedException || e is PlatformNotSupportedException) { }
            preferred.AddRange(others);
            return preferred;
        }

        private void ReceiveLoop()
        {
            var buffer = new byte[9000];
            while (!_disposed)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int n;
                try { n = _receive.ReceiveFrom(buffer, ref from); }
                catch (SocketException) { if (_disposed) return; Thread.Sleep(50); continue; } // z. B. ICMP-Fehler
                catch (ObjectDisposedException) { return; }
                DnsMessage m;
                if (!DnsMessage.TryParse(buffer, n, out m)) continue;
                try { _handler(m, (IPEndPoint)from); }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException) { }
            }
        }

        /// <summary>Sendet je Schnittstelle; der Nachrichteninhalt darf von deren Adresse abhaengen.</summary>
        public void Multicast(Func<IPAddress, DnsMessage> build)
        {
            foreach (var s in _senders)
                try { s.Value.SendTo(build(s.Key).ToBytes(), Group); }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException) { }
        }

        public void Unicast(Func<IPAddress, DnsMessage> build, IPEndPoint to)
        {
            foreach (var s in _senders)
                try { s.Value.SendTo(build(s.Key).ToBytes(), to); return; }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException) { }
        }

        public void Dispose()
        {
            _disposed = true;
            _receive.Close();
            foreach (var s in _senders) s.Value.Close();
        }
    }

    /// <summary>Macht eine LAN-Partie per DNS-SD bekannt.</summary>
    public sealed class LanAdvertiser : IDisposable
    {
        private const string Service = ProtocolInfo.LanServiceType + ".local";
        private const string Meta = "_services._dns-sd._udp.local";
        private readonly MulticastChannel _channel;
        private readonly string _instance, _host;
        private readonly int _port;
        private readonly Dictionary<string, string> _text;
        private readonly Timer _timer;

        public LanAdvertiser(string displayName, int port, Dictionary<string, string> text)
        {
            string unique = Guid.NewGuid().ToString("N").Substring(0, 6);
            string label = displayName.Length > 24 ? displayName.Substring(0, 24) : displayName;
            _instance = DnsMessage.Escape(label + " " + unique) + "." + Service;
            _host = "chessmaster-" + unique + ".local";
            _port = port;
            _text = text;
            _channel = new MulticastChannel(OnMessage);
            // RFC 6762 8.3: mindestens zwei Ankuendigungen; danach regelmaessig auffrischen.
            Announce(120);
            _timer = new Timer(_ => Announce(120), null, 1000, 20000);
        }

        private DnsMessage Build(IPAddress local, uint ttl, ushort id = 0)
        {
            var m = new DnsMessage { IsResponse = true, Id = id };
            m.Answers.Add(new DnsMessage.Record { Name = Service, Type = DnsMessage.Ptr, Ttl = ttl, Target = _instance });
            m.Additional.Add(new DnsMessage.Record { Name = _instance, Type = DnsMessage.Srv, Ttl = ttl, CacheFlush = true, Port = (ushort)_port, Target = _host });
            m.Additional.Add(new DnsMessage.Record { Name = _instance, Type = DnsMessage.Txt, Ttl = ttl, CacheFlush = true, Text = _text });
            m.Additional.Add(new DnsMessage.Record { Name = _host, Type = DnsMessage.A, Ttl = ttl, CacheFlush = true, Address = local });
            return m;
        }

        private void Announce(uint ttl) { _channel.Multicast(ip => Build(ip, ttl)); }

        private void OnMessage(DnsMessage m, IPEndPoint from)
        {
            if (m.IsResponse) return;
            foreach (var q in m.Questions)
            {
                bool meta = Same(q.Name, Meta) && (q.Type == DnsMessage.Ptr || q.Type == DnsMessage.Any);
                bool match = Same(q.Name, Service) && (q.Type == DnsMessage.Ptr || q.Type == DnsMessage.Any)
                    || Same(q.Name, _instance) || Same(q.Name, _host);
                if (!match && !meta) continue;
                Func<IPAddress, DnsMessage> build = ip =>
                {
                    if (!meta) return Build(ip, 120, from.Port == 5353 ? (ushort)0 : m.Id);
                    var r = new DnsMessage { IsResponse = true };
                    r.Answers.Add(new DnsMessage.Record { Name = Meta, Type = DnsMessage.Ptr, Ttl = 120, Target = Service });
                    return r;
                };
                // Einfache Resolver ohne Port 5353 erwarten eine direkte Antwort (RFC 6762 6.7).
                if (from.Port != 5353) _channel.Unicast(build, from);
                _channel.Multicast(build);
                return;
            }
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public void Dispose()
        {
            _timer.Dispose();
            Announce(0); // Abmeldung
            _channel.Dispose();
        }
    }

    public sealed class LanService
    {
        public string Id;
        public string Address;
        public int Port;
        public Dictionary<string, string> Text;
        public string Get(string key) { string v; return Text != null && Text.TryGetValue(key, out v) ? v : null; }
        public string Url { get { return "ws://" + Address + ":" + Port + ProtocolInfo.WebSocketPath; } }
    }

    /// <summary>Sucht LAN-Partien. Services liefert eine threadsichere Momentaufnahme.</summary>
    public sealed class LanBrowser : IDisposable
    {
        private const string Service = ProtocolInfo.LanServiceType + ".local";
        private sealed class Entry { public LanService Service; public DateTime Expires; }
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly MulticastChannel _channel;
        private readonly Timer _timer;

        public LanBrowser()
        {
            _channel = new MulticastChannel(OnMessage);
            _timer = new Timer(_ => Query(), null, 0, 3000);
        }

        public void Query()
        {
            var m = new DnsMessage();
            m.Questions.Add(new DnsMessage.Question { Name = Service, Type = DnsMessage.Ptr });
            _channel.Multicast(_ => m);
        }

        public List<LanService> Services
        {
            get
            {
                var list = new List<LanService>();
                lock (_entries)
                    foreach (var e in _entries.Values) if (e.Expires > DateTime.UtcNow) list.Add(e.Service);
                list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                return list;
            }
        }

        private void OnMessage(DnsMessage m, IPEndPoint from)
        {
            if (!m.IsResponse) return;
            var all = new List<DnsMessage.Record>(m.Answers);
            all.AddRange(m.Additional);
            foreach (var ptr in all)
            {
                if (ptr.Type != DnsMessage.Ptr || !string.Equals(ptr.Name, Service, StringComparison.OrdinalIgnoreCase)) continue;
                if (ptr.Ttl == 0) { lock (_entries) _entries.Remove(ptr.Target); continue; }
                DnsMessage.Record srv = null, txt = null, a = null;
                foreach (var r in all)
                {
                    if (r.Type == DnsMessage.Srv && string.Equals(r.Name, ptr.Target, StringComparison.OrdinalIgnoreCase)) srv = r;
                    if (r.Type == DnsMessage.Txt && string.Equals(r.Name, ptr.Target, StringComparison.OrdinalIgnoreCase)) txt = r;
                }
                if (srv == null) continue;
                foreach (var r in all) if (r.Type == DnsMessage.A && string.Equals(r.Name, srv.Target, StringComparison.OrdinalIgnoreCase)) a = r;
                // Die Absenderadresse ist nachweislich erreichbar; der A-Eintrag dient nur als Rueckfall.
                var address = IPAddress.IsLoopback(from.Address) && a != null ? a.Address : from.Address;
                var service = new LanService { Id = ptr.Target, Address = address.ToString(), Port = srv.Port, Text = txt == null ? new Dictionary<string, string>() : txt.Text };
                lock (_entries)
                {
                    Entry old;
                    // Auf Rechnern mit mehreren Netzen die erste gefundene Nicht-Loopback-Adresse beibehalten.
                    if (_entries.TryGetValue(ptr.Target, out old) && old.Expires > DateTime.UtcNow && !old.Service.Address.StartsWith("127.")) service.Address = old.Service.Address;
                    _entries[ptr.Target] = new Entry { Service = service, Expires = DateTime.UtcNow.AddSeconds(Math.Min(ptr.Ttl, 120)) };
                }
            }
        }

        public void Dispose() { _timer.Dispose(); _channel.Dispose(); }
    }
}
