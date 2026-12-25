using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace ChessMaster.Lan
{
    /// <summary>Teilmenge des DNS-Nachrichtenformats (RFC 1035, 2782, 6762, 6763), die DNS-SD benoetigt.</summary>
    internal sealed class DnsMessage
    {
        public const ushort A = 1, Ptr = 12, Txt = 16, Srv = 33, Any = 255;

        internal sealed class Question { public string Name; public ushort Type; public bool UnicastResponse; }
        internal sealed class Record
        {
            public string Name; public ushort Type; public uint Ttl; public bool CacheFlush;
            public string Target; public ushort Port; public IPAddress Address;
            public Dictionary<string, string> Text;
        }

        public ushort Id;
        public bool IsResponse;
        public readonly List<Question> Questions = new List<Question>();
        public readonly List<Record> Answers = new List<Record>();
        public readonly List<Record> Additional = new List<Record>();

        // ---------- Schreiben ----------

        public byte[] ToBytes()
        {
            var ms = new MemoryStream();
            U16(ms, Id); U16(ms, (ushort)(IsResponse ? 0x8400 : 0));
            U16(ms, (ushort)Questions.Count); U16(ms, (ushort)Answers.Count); U16(ms, 0); U16(ms, (ushort)Additional.Count);
            foreach (var q in Questions) { WriteName(ms, q.Name); U16(ms, q.Type); U16(ms, (ushort)(1 | (q.UnicastResponse ? 0x8000 : 0))); }
            foreach (var r in Answers) WriteRecord(ms, r);
            foreach (var r in Additional) WriteRecord(ms, r);
            return ms.ToArray();
        }

        private static void WriteRecord(MemoryStream ms, Record r)
        {
            WriteName(ms, r.Name); U16(ms, r.Type); U16(ms, (ushort)(1 | (r.CacheFlush ? 0x8000 : 0)));
            U16(ms, (ushort)(r.Ttl >> 16)); U16(ms, (ushort)r.Ttl);
            var data = new MemoryStream();
            switch (r.Type)
            {
                case A: data.Write(r.Address.GetAddressBytes(), 0, 4); break;
                case Ptr: WriteName(data, r.Target); break;
                case Srv: U16(data, 0); U16(data, 0); U16(data, r.Port); WriteName(data, r.Target); break;
                case Txt:
                    foreach (var kv in r.Text)
                    {
                        var b = Encoding.UTF8.GetBytes(kv.Key + "=" + kv.Value);
                        int n = Math.Min(255, b.Length);
                        data.WriteByte((byte)n); data.Write(b, 0, n);
                    }
                    if (data.Length == 0) data.WriteByte(0);
                    break;
            }
            U16(ms, (ushort)data.Length);
            data.WriteTo(ms);
        }

        /// <summary>Namen sind punktgetrennt; Punkte und Backslashes im Instanznamen werden mit "\" maskiert.</summary>
        private static void WriteName(MemoryStream ms, string name)
        {
            foreach (string label in SplitLabels(name))
            {
                var b = Encoding.UTF8.GetBytes(label);
                if (b.Length == 0 || b.Length > 63) throw new FormatException("DNS-Label ist ungueltig.");
                ms.WriteByte((byte)b.Length); ms.Write(b, 0, b.Length);
            }
            ms.WriteByte(0);
        }

        internal static string Escape(string label) { return label.Replace("\\", "\\\\").Replace(".", "\\."); }

        internal static List<string> SplitLabels(string name)
        {
            var labels = new List<string>();
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] == '\\' && i + 1 < name.Length) sb.Append(name[++i]);
                else if (name[i] == '.') { labels.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(name[i]);
            }
            if (sb.Length > 0) labels.Add(sb.ToString());
            return labels;
        }

        private static void U16(Stream s, ushort v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }

        // ---------- Lesen ----------

        public static bool TryParse(byte[] data, int length, out DnsMessage message)
        {
            message = null;
            try
            {
                int p = 0;
                var m = new DnsMessage { Id = R16(data, length, ref p) };
                m.IsResponse = (R16(data, length, ref p) & 0x8000) != 0;
                int qd = R16(data, length, ref p), an = R16(data, length, ref p), ns = R16(data, length, ref p), ar = R16(data, length, ref p);
                for (int i = 0; i < qd; i++)
                {
                    var q = new Question { Name = ReadName(data, length, ref p), Type = R16(data, length, ref p) };
                    q.UnicastResponse = (R16(data, length, ref p) & 0x8000) != 0;
                    m.Questions.Add(q);
                }
                for (int i = 0; i < an + ns + ar; i++)
                {
                    var r = ReadRecord(data, length, ref p);
                    if (r != null && (i < an || i >= an + ns)) (i < an ? m.Answers : m.Additional).Add(r);
                }
                message = m;
                return true;
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is IndexOutOfRangeException) { return false; }
        }

        private static Record ReadRecord(byte[] d, int len, ref int p)
        {
            var r = new Record { Name = ReadName(d, len, ref p), Type = R16(d, len, ref p) };
            r.CacheFlush = (R16(d, len, ref p) & 0x8000) != 0;
            r.Ttl = ((uint)R16(d, len, ref p) << 16) | R16(d, len, ref p);
            int size = R16(d, len, ref p), end = p + size, q = p;
            if (end > len) throw new FormatException();
            p = end;
            switch (r.Type)
            {
                case A:
                    if (size != 4) throw new FormatException();
                    r.Address = new IPAddress(new[] { d[q], d[q + 1], d[q + 2], d[q + 3] });
                    return r;
                case Ptr: r.Target = ReadName(d, len, ref q); return r;
                case Srv: q += 4; r.Port = R16(d, len, ref q); r.Target = ReadName(d, len, ref q); return r;
                case Txt:
                    r.Text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (q < end)
                    {
                        int n = d[q++];
                        if (q + n > end) throw new FormatException();
                        string s = Encoding.UTF8.GetString(d, q, n);
                        q += n;
                        int eq = s.IndexOf('=');
                        if (eq > 0) r.Text[s.Substring(0, eq)] = s.Substring(eq + 1);
                    }
                    return r;
                default: return null;
            }
        }

        private static string ReadName(byte[] d, int len, ref int p)
        {
            var sb = new StringBuilder();
            int pos = p, jumps = 0;
            bool jumped = false;
            while (true)
            {
                if (pos >= len) throw new FormatException();
                int n = d[pos++];
                if (n == 0) break;
                if ((n & 0xC0) == 0xC0)
                {
                    if (pos >= len || ++jumps > 16) throw new FormatException();
                    int target = ((n & 0x3F) << 8) | d[pos++];
                    if (!jumped) p = pos;
                    jumped = true;
                    pos = target;
                    continue;
                }
                if (n > 63 || pos + n > len || sb.Length > 1024) throw new FormatException();
                if (sb.Length > 0) sb.Append('.');
                sb.Append(Escape(Encoding.UTF8.GetString(d, pos, n)));
                pos += n;
            }
            if (!jumped) p = pos;
            return sb.ToString();
        }

        private static ushort R16(byte[] d, int len, ref int p)
        {
            if (p + 2 > len) throw new FormatException();
            ushort v = (ushort)((d[p] << 8) | d[p + 1]);
            p += 2;
            return v;
        }
    }
}
