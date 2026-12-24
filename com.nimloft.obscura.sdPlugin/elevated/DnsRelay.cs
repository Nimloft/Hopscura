// Hopscura's own DNS service, run by the SYSTEM DNS task (New-DnsKeeperScript in Hopscura.cmd) for the choices Windows
// cannot do itself: spreading lookups over several providers, Oblivious DNS, and providers without a usable DNS over HTTPS.
// It answers on a loopback address only, reaches providers from the VPN adapter only, and never sends an unencrypted lookup.
// Oblivious DNS follows RFC 9230, with the hybrid encryption of RFC 9180. C# 5, because Windows PowerShell compiles it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {

public sealed class DnsUpstream {
    public string Key = "", Tls = "", Target = "";   // Exactly one of: DNS over TLS name, oblivious target.
    public string[] Addresses = new string[0];                 // Of the server itself, so no lookup is needed to reach it.
    internal int Fails; internal DateTime RestUntil; internal long Answered;
    internal byte[] KeyId, PublicKey; internal DateTime KeyRead;
}

public static class DnsRelay {
    const int Attempt = 3000, NextAfter = 1500, Rest = 30, KeepOpen = 8, MostAtOnce = 256, Lines = 8;
    static DnsUpstream[] upstreams = new DnsUpstream[0];
    static string[] relays = new string[0];                    // "https://host/path|address"
    static bool spread;
    static byte[] secret = new byte[0];
    static int relayNow, active;
    public static Func<DnsUpstream, byte[], byte[]> TestAnswer;  // Tests only: answers in place of the providers.
    public static string TestSource;                           // Tests only: the local address to use instead of the VPN's.

    public static void Start(string address, int port, DnsUpstream[] servers, string[] obliviousRelays, bool spreadSites, byte[] key) {
        upstreams = servers; relays = obliviousRelays ?? new string[0]; spread = spreadSites; secret = key ?? new byte[0];
        through = null; Listen(address, port);
    }
    // Answers with the help of another program on this computer, such as dnsproxy, instead of asking providers itself.
    public static void Listen(string address, int port, Func<byte[], byte[]> ask) { through = ask; Listen(address, port); }
    static Func<byte[], byte[]> through;
    static void Listen(string address, int port) {
        ThreadPool.SetMinThreads(64, 64);
        var at = new IPEndPoint(IPAddress.Parse(address), port);
        if (!IPAddress.IsLoopback(at.Address)) throw new ArgumentException("Only a loopback address.");
        var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        udp.ExclusiveAddressUse = true;
        udp.IOControl(unchecked((int)0x9800000C), new byte[4], null);   // A client that went away must not stop the loop.
        udp.Bind(at);
        var tcp = new TcpListener(at); tcp.ExclusiveAddressUse = true; tcp.Start();
        Run(() => ServeUdp(udp)); Run(() => ServeTcp(tcp));
    }
    static void Run(Action work) { var t = new Thread(() => work()); t.IsBackground = true; t.Start(); }

    // How many lookups each provider answered since the start. Counts only, no names.
    public static string Counts() { return string.Join(";", upstreams.Select(u => u.Key + "=" + Interlocked.Read(ref u.Answered))); }

    // ---- Windows' side
    static void ServeUdp(Socket udp) {
        var buffer = new byte[4096];
        while (true) {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int size;
            try { size = udp.ReceiveFrom(buffer, ref from); } catch (SocketException) { continue; } catch (ObjectDisposedException) { return; }
            if (size < 17 || (buffer[2] & 0x80) != 0) continue;
            var query = Cut(buffer, 0, size);
            if (Interlocked.Increment(ref active) > MostAtOnce) { Interlocked.Decrement(ref active); continue; }
            ThreadPool.QueueUserWorkItem(_ => {
                try {
                    var reply = Answer(query);
                    if (reply.Length > Room(query)) reply = Short(reply);
                    udp.SendTo(reply, from);
                } catch (Exception) { } finally { Interlocked.Decrement(ref active); }
            });
        }
    }
    static void ServeTcp(TcpListener tcp) {
        while (true) {
            TcpClient client;
            try { client = tcp.AcceptTcpClient(); } catch (SocketException) { continue; } catch (InvalidOperationException) { return; }
            if (Interlocked.Increment(ref active) > MostAtOnce) { Interlocked.Decrement(ref active); client.Close(); continue; }
            ThreadPool.QueueUserWorkItem(_ => {
                try {
                    client.ReceiveTimeout = client.SendTimeout = 5000;
                    var s = client.GetStream();
                    while (true) {
                        var head = Read(s, 2);
                        var query = Read(s, head[0] << 8 | head[1]);
                        if (query.Length < 17) return;
                        var frame = Framed(Answer(query));
                        s.Write(frame, 0, frame.Length);
                    }
                } catch (Exception) { } finally { client.Close(); Interlocked.Decrement(ref active); }
            });
        }
    }
    // Windows repeats a lookup it is still waiting for. Join the one under way instead of asking twice.
    static readonly Dictionary<string, Task<byte[]>> waiting = new Dictionary<string, Task<byte[]>>();
    static byte[] Answer(byte[] query) {
        string same = Convert.ToBase64String(query, 2, query.Length - 2);
        Task<byte[]> work;
        lock (waiting) if (!waiting.TryGetValue(same, out work)) {
            work = waiting[same] = Task.Factory.StartNew(() => {
                try { return AskAliasAgain(through != null ? through(query) : Forward(query)); } finally { lock (waiting) waiting.Remove(same); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        byte[] reply;
        try { reply = (byte[])work.Result.Clone(); } catch (AggregateException) { reply = Failed(query); }
        reply[0] = query[0]; reply[1] = query[1];
        return reply;
    }

    // ---- Choosing a provider
    // One that has not answered after a moment is joined by the next. It then rests, so later lookups skip it.
    // One that works but could not look the name up gets a second opinion from a single other provider, not from all of them.
    static byte[] Forward(byte[] query) {
        bool added; var sent = Prepare(query, out added);
        var order = Order(Site(query)); var tasks = new List<Task<byte[]>>(); int next = 0, stop = order.Length; bool again = false; byte[] failure = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true) {
            if (next < stop) { var u = order[next++]; tasks.Add(Task.Factory.StartNew(() => Try(u, sent), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)); }
            else if (tasks.Count == 0) {
                if (failure != null) return failure;
                // Everything failed at once: one more round, for a connection that was closed or refused in passing.
                if (again || clock.ElapsedMilliseconds > 4000) throw new IOException("No provider answered.");
                again = true; next = 0; Thread.Sleep(150); continue;
            }
            int left = 9000 - (int)clock.ElapsedMilliseconds;
            if (left <= 0) { if (failure != null) return failure; throw new TimeoutException(); }
            int done = Task.WaitAny(tasks.ToArray(), next < stop ? Math.Min(left, NextAfter) : left);
            while (done >= 0) {
                var reply = tasks[done].Result; tasks.RemoveAt(done);
                if (reply != null) {
                    if (added) reply = WithoutOptions(reply);
                    if ((reply[3] & 15) != 2 || failure != null) return reply;
                    failure = reply; stop = tasks.Count > 0 ? next : Math.Min(next + 1, order.Length);
                }
                if (tasks.Count == 0) break;
                done = Task.WaitAny(tasks.ToArray(), 0);
            }
        }
    }
    static byte[] Try(DnsUpstream u, byte[] query) {
        try {
            var reply = TestAnswer != null ? TestAnswer(u, query) : u.Target != "" ? Oblivious(u, query) : OverTls(u, query);
            if (reply.Length < 12 || (reply[2] & 0x80) == 0 || (reply[3] & 15) == 5) throw new IOException("Refused.");
            u.Fails = 0; u.RestUntil = default(DateTime);
            if ((reply[3] & 15) != 2 || upstreams.Length == 1) Interlocked.Increment(ref u.Answered);
            return reply;
        } catch (Exception) {
            if (Interlocked.Increment(ref u.Fails) >= 2) u.RestUntil = DateTime.UtcNow.AddSeconds(Rest);
            return null;
        }
    }
    static DnsUpstream[] Order(string site) {
        var list = upstreams.AsEnumerable();
        // Every site ranks the providers in its own fixed order. Without the key, nobody can tell which site goes where.
        if (spread) list = list.OrderByDescending(u => { using (var h = new HMACSHA256(secret)) return BitConverter.ToUInt64(h.ComputeHash(Encoding.ASCII.GetBytes(site + "\0" + u.Key)), 0); });
        var now = DateTime.UtcNow;
        return list.OrderBy(u => u.RestUntil > now ? 1 : 0).ToArray();
    }
    public static string FirstFor(string site) { return Order(site)[0].Key; }

    // The registrable part of a name, near enough: www.example.com and cdn.example.com belong together, and so do names under co.uk.
    static readonly HashSet<string> second = new HashSet<string>("ac co com edu gob gouv gov govt ltd me mil net ne nom or org plc sch".Split(' '));
    public static string SiteOf(string name) {
        var p = name.TrimEnd('.').ToLowerInvariant().Split('.');
        int keep = p.Length > 2 && p[p.Length - 1].Length == 2 && second.Contains(p[p.Length - 2]) ? 3 : 2;
        return string.Join(".", p.Skip(Math.Max(0, p.Length - keep)));
    }
    static string Site(byte[] m) {
        var name = new StringBuilder(); int at = 12;
        while (at < m.Length && m[at] != 0) { int n = m[at++]; if (n > 63 || at + n > m.Length) break; name.Append(Encoding.ASCII.GetString(m, at, n)).Append('.'); at += n; }
        return SiteOf(name.ToString());
    }

    // ---- DNS messages
    static int Room(byte[] query) {                            // What the client accepts over UDP.
        int at = Options(query);
        return at < 0 ? 512 : Math.Max(512, Math.Min(4096, query[at + 3] << 8 | query[at + 4]));
    }
    static int Skip(byte[] m, int at) {                        // Past a name.
        while (true) { if (m[at] == 0) return at + 1; if ((m[at] & 0xC0) == 0xC0) return at + 2; at += m[at] + 1; }
    }
    static int Questions(byte[] m) { int at = 12; for (int i = m[4] << 8 | m[5]; i > 0; i--) at = Skip(m, at) + 4; return at; }
    static int Options(byte[] m) {                             // Where the EDNS record starts, or -1.
        try {
            int at = Questions(m);
            for (int i = (m[6] << 8 | m[7]) + (m[8] << 8 | m[9]) + (m[10] << 8 | m[11]); i > 0; i--) {
                int start = at; at = Skip(m, at);
                if (m[at] == 0 && m[at + 1] == 41) return start;
                at += 10 + (m[at + 8] << 8 | m[at + 9]);
            }
        } catch (IndexOutOfRangeException) { }
        return -1;
    }
    // Ask for no part of the address to be passed on (RFC 7871), and pad to 128 bytes so the length says nothing (RFC 8467).
    static byte[] Prepare(byte[] query, out bool added) {
        added = query[6] + query[7] + query[8] + query[9] + query[10] + query[11] == 0;
        if (!added) return query;
        int bare = query.Length + 11 + 8 + 4, pad = (128 - bare % 128) % 128;
        var m = new byte[bare + pad]; Buffer.BlockCopy(query, 0, m, 0, query.Length);
        int at = query.Length; m[11] = 1;
        new byte[] { 0, 0, 41, 4, 208, 0, 0, 0, 0, (byte)((12 + pad) >> 8), (byte)(12 + pad), 0, 8, 0, 4, 0, 1, 0, 0, 0, 12, (byte)(pad >> 8), (byte)pad }.CopyTo(m, at);
        return m;
    }
    // The key that hides a site's name (ECH) is in its HTTPS record. When that is behind an alias, the cache of Windows 11 later gives browsers
    // only the alias, and the name goes out readable. Not keeping the alias makes it ask again, so the record is always there.
    // Other lookups keep their alias, and so does an answer without such a record.
    public static byte[] AskAliasAgain(byte[] m) {
        try {
            const int Alias = 5, Https = 65;
            int at = Questions(m); if ((m[4] << 8 | m[5]) != 1 || (m[at - 4] << 8 | m[at - 3]) != Https) return m;
            var aliases = new List<int>(); bool found = false;
            for (int i = m[6] << 8 | m[7]; i > 0; i--) {
                at = Skip(m, at); int type = m[at] << 8 | m[at + 1];
                if (type == Alias) aliases.Add(at + 4); else if (type == Https) found = true;
                at += 10 + (m[at + 8] << 8 | m[at + 9]);
            }
            if (!found || at > m.Length) return m;
            foreach (int time in aliases) for (int i = 0; i < 4; i++) m[time + i] = 0;
        } catch (IndexOutOfRangeException) { }
        return m;
    }
    static byte[] WithoutOptions(byte[] m) {                   // Windows did not ask for them.
        int at = Options(m); if (at < 0) return m;
        int end = at + 11 + (m[at + 9] << 8 | m[at + 10]); if (end > m.Length) return m;
        var o = Join(Cut(m, 0, at), Cut(m, end, m.Length - end)); int n = (o[10] << 8 | o[11]) - 1; o[10] = (byte)(n >> 8); o[11] = (byte)n;
        return o;
    }
    static byte[] Bare(byte[] m) { var o = Cut(m, 0, Questions(m)); for (int i = 6; i < 12; i++) o[i] = 0; return o; }
    static byte[] Short(byte[] m) { var o = Bare(m); o[2] |= 2; return o; }     // The client asks again over TCP.
    static byte[] Failed(byte[] query) {
        byte[] o; try { o = Bare(query); } catch (Exception) { o = Cut(query, 0, 12); for (int i = 4; i < 12; i++) o[i] = 0; }
        o[2] = (byte)(0x80 | query[2] & 0x79); o[3] = 0x82; return o;
    }

    // ---- Encrypted connections, bound to the VPN adapter. Kept open for a few seconds, for the next lookup.
    sealed class Link : IDisposable {
        public TcpClient Tcp; public SslStream Tls; public DateTime Used;
        public void Dispose() { try { if (Tls != null) Tls.Dispose(); } catch (Exception) { } Tcp.Close(); }
    }
    static readonly Dictionary<string, Stack<Link>> idle = new Dictionary<string, Stack<Link>>();
    static IPAddress source; static DateTime sourceRead;
    static IPAddress Source() {
        if (TestSource != null) return IPAddress.Parse(TestSource);
        lock (idle) {
            if (source != null && (DateTime.UtcNow - sourceRead).TotalSeconds < 2) return source;
            source = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && (n.Name.StartsWith("Obscura", StringComparison.OrdinalIgnoreCase) || n.Description.StartsWith("Obscura", StringComparison.OrdinalIgnoreCase)))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            sourceRead = DateTime.UtcNow;
            if (source == null) throw new IOException("The VPN is not connected.");
            return source;
        }
    }
    static Link Open(string address, int port, string name, IPAddress from) {
        var link = new Link { Tcp = new TcpClient(new IPEndPoint(from, 0)) };
        try {
            link.Tcp.NoDelay = true; link.Tcp.ReceiveTimeout = link.Tcp.SendTimeout = Attempt;
            var wait = link.Tcp.BeginConnect(IPAddress.Parse(address), port, null, null);
            if (!wait.AsyncWaitHandle.WaitOne(Attempt)) throw new TimeoutException();
            link.Tcp.EndConnect(wait);
            link.Tls = new SslStream(link.Tcp.GetStream(), false);                         // Windows checks the certificate and its name.
            link.Tls.AuthenticateAsClient(name, null, Protocols, false);
            return link;
        } catch (Exception) { link.Dispose(); throw; }
    }
    static readonly SslProtocols Protocols = SslProtocols.Tls12 | (Environment.OSVersion.Version.Build >= 20348 ? (SslProtocols)12288 : SslProtocols.None);
    static T Use<T>(string[] addresses, int port, string name, Func<Stream, T> talk) {
        var from = Source(); string key = from + ">" + name + ":" + port;
        // Providers refuse a burst of new connections, so lookups share a few and wait their turn.
        SemaphoreSlim turn; lock (idle) if (!turns.TryGetValue(key, out turn)) turn = turns[key] = new SemaphoreSlim(Lines);
        if (!turn.Wait(Attempt)) throw new TimeoutException();
        try { return Connected(addresses, port, name, from, key, talk); } finally { turn.Release(); }
    }
    static readonly Dictionary<string, SemaphoreSlim> turns = new Dictionary<string, SemaphoreSlim>();
    static T Connected<T>(string[] addresses, int port, string name, IPAddress from, string key, Func<Stream, T> talk) {
        while (true) {
            Link old = null;
            lock (idle) { Stack<Link> s; if (idle.TryGetValue(key, out s) && s.Count > 0) old = s.Pop(); }
            if (old == null) break;
            if ((DateTime.UtcNow - old.Used).TotalSeconds < KeepOpen) { try { return Talk(old, key, talk); } catch (IOException) { } }   // Closed meanwhile: use a new one.
            else old.Dispose();
        }
        Exception why = new IOException("No address.");
        foreach (var address in addresses) {
            Link link; try { link = Open(address, port, name, from); } catch (Exception e) { why = e; continue; }
            return Talk(link, key, talk);
        }
        throw why;
    }
    static T Talk<T>(Link link, string key, Func<Stream, T> talk) {
        T result; try { result = talk(link.Tls); } catch (Exception) { link.Dispose(); throw; }
        link.Used = DateTime.UtcNow;
        lock (idle) { Stack<Link> s; if (!idle.TryGetValue(key, out s)) s = idle[key] = new Stack<Link>(); if (s.Count < Lines) { s.Push(link); return result; } }
        link.Dispose(); return result;
    }
    static byte[] OverTls(DnsUpstream u, byte[] query) {
        return Use(u.Addresses, 853, u.Tls, s => {
            var frame = Framed(query); s.Write(frame, 0, frame.Length); s.Flush();
            var head = Read(s, 2); var reply = Read(s, head[0] << 8 | head[1]);
            if (reply.Length < 12 || reply[0] != query[0] || reply[1] != query[1]) throw new IOException("Unexpected reply.");
            return reply;
        });
    }
    static byte[] Http(string[] addresses, Uri url, string type, byte[] body, out int code) {
        int status = 0;
        var result = Use(addresses, url.Port, url.Host, s => {
            var head = Encoding.ASCII.GetBytes((body == null ? "GET " : "POST ") + url.PathAndQuery + " HTTP/1.1\r\nHost: " + url.Host + "\r\n" +
                (body == null ? "" : "Content-Type: " + type + "\r\nAccept: " + type + "\r\nContent-Length: " + body.Length + "\r\n") + "\r\n");
            var all = body == null ? head : Join(head, body); s.Write(all, 0, all.Length); s.Flush();
            status = int.Parse(Line(s).Split(' ')[1]);
            int size = -1; bool chunked = false; string line;
            while ((line = Line(s)) != "") {
                var p = line.Split(new[] { ':' }, 2); string name = p[0].Trim().ToLowerInvariant(), value = p.Length > 1 ? p[1].Trim() : "";
                if (name == "content-length") size = int.Parse(value); else if (name == "transfer-encoding") chunked = value.ToLowerInvariant().Contains("chunked");
            }
            if (!chunked) { if (size < 0 || size > 65535) throw new InvalidDataException("Unexpected reply."); return Read(s, size); }
            var parts = new byte[0];
            while (true) {
                int n = Convert.ToInt32(Line(s).Split(';')[0].Trim(), 16); if (n < 0 || parts.Length + n > 65535) throw new InvalidDataException("Unexpected reply.");
                if (n == 0) { while (Line(s) != "") { } return parts; }
                parts = Join(parts, Read(s, n)); Line(s);
            }
        });
        code = status; return result;
    }
    static string Line(Stream s) {
        var line = new StringBuilder();
        while (true) { int b = s.ReadByte(); if (b < 0) throw new IOException("Closed."); if (b == '\n') return line.ToString().TrimEnd('\r'); if (line.Length > 8192) throw new InvalidDataException("Too long."); line.Append((char)b); }
    }

    // ---- Oblivious DNS. The relay sees who asks but not what. The provider sees what, but only the relay's address.
    static byte[] Oblivious(DnsUpstream u, byte[] query) {
        var q = (byte[])query.Clone(); q[0] = q[1] = 0;
        var target = new Uri(u.Target); int code = 0;
        for (int attempt = 0; attempt < 2; attempt++) {
            byte[] id, key; ReadKey(u, target, attempt > 0, out id, out key);
            var plain = Join(Sized(q), Sized(new byte[0])); var aad = Join(new byte[] { 1 }, Sized(id));
            var box = Seal(key, Encoding.ASCII.GetBytes("odoh query"), aad, plain);
            int n = relayNow; var relay = relays[n % relays.Length].Split('|');
            var via = new Uri(relay[0] + "?targethost=" + Uri.EscapeDataString(target.Host) + "&targetpath=" + Uri.EscapeDataString(target.AbsolutePath));
            byte[] reply;
            // One relay at a time, so that only one of them learns the address. Another takes over when it fails.
            try { reply = Http(new[] { relay[1] }, via, "application/oblivious-dns-message", Join(aad, Sized(Join(box.Sender, box.Text))), out code); }
            catch (Exception) { Interlocked.CompareExchange(ref relayNow, n + 1, n); throw; }
            if (code == 400 || code == 401) continue;          // Most likely a new key.
            if (code != 200) { Interlocked.CompareExchange(ref relayNow, n + 1, n); break; }
            return Unseal(box, plain, reply);
        }
        throw new IOException("HTTP " + code);
    }
    static void ReadKey(DnsUpstream u, Uri target, bool again, out byte[] id, out byte[] key) {
        lock (u) {
            if (again || u.PublicKey == null || (DateTime.UtcNow - u.KeyRead).TotalHours >= 6) {
                int code; var b = Http(u.Addresses, new Uri("https://" + target.Host + "/.well-known/odohconfigs"), "", null, out code);
                if (code != 200) throw new IOException("HTTP " + code);
                ParseKey(b, out u.KeyId, out u.PublicKey); u.KeyRead = DateTime.UtcNow;
            }
            id = u.KeyId; key = u.PublicKey;
        }
    }
    public static void ParseKey(byte[] b, out byte[] id, out byte[] key) {
        for (int at = 2; at + 4 <= b.Length; ) {
            int version = b[at] << 8 | b[at + 1], size = b[at + 2] << 8 | b[at + 3]; at += 4; if (at + size > b.Length) break;
            var c = Cut(b, at, size); at += size;
            // X25519, HKDF-SHA256 and AES-128-GCM, the set that providers publish.
            if (version != 1 || size != 40 || c[0] != 0 || c[1] != 0x20 || c[2] != 0 || c[3] != 1 || c[4] != 0 || c[5] != 1 || c[6] != 0 || c[7] != 32) continue;
            key = Cut(c, 8, 32); id = Expand(Extract(c, new byte[0]), Encoding.ASCII.GetBytes("odoh key id"), 32); return;
        }
        throw new InvalidDataException("No usable key.");
    }
    sealed class Box { public byte[] Sender, Text, Exporter; }
    static readonly byte[] KemSuite = { 75, 69, 77, 0, 0x20 }, Suite = { 72, 80, 75, 69, 0, 0x20, 0, 1, 0, 1 }, None = new byte[0];
    static byte[] LabeledExtract(byte[] suite, byte[] salt, string label, byte[] key) { return Extract(Join(Encoding.ASCII.GetBytes("HPKE-v1"), suite, Encoding.ASCII.GetBytes(label), key), salt); }
    static byte[] LabeledExpand(byte[] suite, byte[] key, string label, byte[] info, int size) { return Expand(key, Join(new byte[] { (byte)(size >> 8), (byte)size }, Encoding.ASCII.GetBytes("HPKE-v1"), suite, Encoding.ASCII.GetBytes(label), info), size); }
    static Box Seal(byte[] receiver, byte[] info, byte[] aad, byte[] plain) { byte[] mine; var shared = Curve.Agree(receiver, null, null, out mine); return Seal(shared, mine, receiver, info, aad, plain); }
    static Box Seal(byte[] agreed, byte[] mine, byte[] receiver, byte[] info, byte[] aad, byte[] plain) {
        var shared = LabeledExpand(KemSuite, LabeledExtract(KemSuite, None, "eae_prk", agreed), "shared_secret", Join(mine, receiver), 32);
        var context = Join(new byte[] { 0 }, LabeledExtract(Suite, None, "psk_id_hash", None), LabeledExtract(Suite, None, "info_hash", info));
        var root = LabeledExtract(Suite, shared, "secret", None);
        return new Box { Sender = mine, Exporter = LabeledExpand(Suite, root, "exp", context, 32),
            Text = Gcm.Run(true, LabeledExpand(Suite, root, "key", context, 16), LabeledExpand(Suite, root, "base_nonce", context, 12), aad, plain) };
    }
    static byte[] Unseal(Box box, byte[] plain, byte[] reply) {
        if (reply.Length < 5 || reply[0] != 2) throw new InvalidDataException("Not an oblivious reply.");
        int n = reply[1] << 8 | reply[2]; if (reply.Length < 5 + n || (reply[3 + n] << 8 | reply[4 + n]) != reply.Length - 5 - n) throw new InvalidDataException("Not an oblivious reply.");
        var nonce = Cut(reply, 3, n);
        var root = Extract(LabeledExpand(Suite, box.Exporter, "sec", Encoding.ASCII.GetBytes("odoh response"), 16), Join(plain, Sized(nonce)));
        var o = Gcm.Run(false, Expand(root, Encoding.ASCII.GetBytes("odoh key"), 16), Expand(root, Encoding.ASCII.GetBytes("odoh nonce"), 12), Join(new byte[] { 2 }, Sized(nonce)), Cut(reply, 5 + n, reply.Length - 5 - n));
        int size = o[0] << 8 | o[1]; if (size > o.Length - 2) throw new InvalidDataException("Not an oblivious reply.");
        return Cut(o, 2, size);
    }
    // For tests, against the published examples: a fixed sender key gives a known result. Returns hex.
    public static string SealWith(string senderPrivate, string senderPublic, string receiver, string info, string aad, string plain) {
        byte[] mine; var shared = Curve.Agree(FromHex(receiver), FromHex(senderPrivate), FromHex(senderPublic), out mine);
        return ToHex(Seal(shared, mine, FromHex(receiver), FromHex(info), FromHex(aad), FromHex(plain)).Text);
    }
    static byte[] FromHex(string s) { return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray(); }
    static string ToHex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    static byte[] Extract(byte[] key, byte[] salt) { using (var h = new HMACSHA256(salt.Length == 0 ? new byte[32] : salt)) return h.ComputeHash(key); }
    static byte[] Expand(byte[] key, byte[] info, int size) {
        var o = new byte[0]; var last = new byte[0];
        using (var h = new HMACSHA256(key)) for (byte i = 1; o.Length < size; i++) { last = h.ComputeHash(Join(last, info, new[] { i })); o = Join(o, last); }
        return Cut(o, 0, size);
    }
    static byte[] Sized(byte[] b) { return Join(new byte[] { (byte)(b.Length >> 8), (byte)b.Length }, b); }
    static byte[] Framed(byte[] b) { return Sized(b); }
    static byte[] Cut(byte[] b, int at, int size) { var o = new byte[size]; Buffer.BlockCopy(b, at, o, 0, size); return o; }
    static byte[] Join(params byte[][] parts) { var o = new byte[parts.Sum(p => p.Length)]; int at = 0; foreach (var p in parts) { Buffer.BlockCopy(p, 0, o, at, p.Length); at += p.Length; } return o; }
    static byte[] Read(Stream s, int size) { var o = new byte[size]; for (int at = 0; at < size; ) { int n = s.Read(o, at, size - at); if (n <= 0) throw new IOException("Closed."); at += n; } return o; }

    // ---- Windows' own cryptography. .NET Framework has no X25519 or AES-GCM of its own.
    static class Curve {
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string id, string provider, int flags);
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptSetProperty(IntPtr h, string name, string value, int size, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptGenerateKeyPair(IntPtr h, out IntPtr key, int bits, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptFinalizeKeyPair(IntPtr key, int flags);
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptExportKey(IntPtr key, IntPtr wrap, string type, byte[] o, int size, out int done, int flags);
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptImportKeyPair(IntPtr h, IntPtr wrap, string type, out IntPtr key, byte[] b, int size, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptSecretAgreement(IntPtr mine, IntPtr theirs, out IntPtr agreed, int flags);
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptDeriveKey(IntPtr agreed, string kdf, IntPtr list, byte[] o, int size, out int done, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptDestroyKey(IntPtr key);
        [DllImport("bcrypt.dll")] static extern int BCryptDestroySecret(IntPtr agreed);
        static readonly IntPtr provider = Provider();
        static IntPtr Provider() { IntPtr h; Check(BCryptOpenAlgorithmProvider(out h, "ECDH", null, 0)); Check(BCryptSetProperty(h, "ECCCurveName", "curve25519", 22, 0)); return h; }
        // With no private key, makes a new one for this message. Returns the shared secret.
        public static byte[] Agree(byte[] theirs, byte[] privateKey, byte[] publicKey, out byte[] mine) {
            IntPtr a = IntPtr.Zero, b = IntPtr.Zero, agreed = IntPtr.Zero; int done;
            try {
                if (privateKey == null) { Check(BCryptGenerateKeyPair(provider, out a, 255, 0)); Check(BCryptFinalizeKeyPair(a, 0)); }
                else {
                    var d = (byte[])privateKey.Clone(); d[0] &= 248; d[31] = (byte)(d[31] & 127 | 64);
                    var full = Join(new byte[] { 0x45, 0x43, 0x4B, 0x56, 32, 0, 0, 0 }, publicKey, new byte[32], d);
                    Check(BCryptImportKeyPair(provider, IntPtr.Zero, "ECCPRIVATEBLOB", out a, full, full.Length, 0));
                }
                var blob = new byte[72]; Check(BCryptExportKey(a, IntPtr.Zero, "ECCPUBLICBLOB", blob, blob.Length, out done, 0)); mine = Cut(blob, 8, 32);
                blob = Join(new byte[] { 0x45, 0x43, 0x4B, 0x50, 32, 0, 0, 0 }, theirs, new byte[32]);
                Check(BCryptImportKeyPair(provider, IntPtr.Zero, "ECCPUBLICBLOB", out b, blob, blob.Length, 0));
                Check(BCryptSecretAgreement(a, b, out agreed, 0));
                var o = new byte[32]; Check(BCryptDeriveKey(agreed, "TRUNCATE", IntPtr.Zero, o, 32, out done, 0));
                Array.Reverse(o);                              // Windows returns this value back to front.
                if (o.All(x => x == 0)) throw new CryptographicException("Bad key.");
                return o;
            } finally { if (agreed != IntPtr.Zero) BCryptDestroySecret(agreed); if (a != IntPtr.Zero) BCryptDestroyKey(a); if (b != IntPtr.Zero) BCryptDestroyKey(b); }
        }
    }
    static void Check(int code) { if (code != 0) throw new CryptographicException("Windows cryptography returned 0x" + code.ToString("X8")); }
    static class Gcm {
        [StructLayout(LayoutKind.Sequential)] struct Info { public int Size, Version; public IntPtr Nonce; public int NonceSize; public IntPtr Aad; public int AadSize; public IntPtr Tag; public int TagSize; public IntPtr Mac; public int MacSize, AadDone; public long Done; public int Flags; }
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string id, string provider, int flags);
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptSetProperty(IntPtr h, string name, string value, int size, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptGenerateSymmetricKey(IntPtr h, out IntPtr key, IntPtr obj, int objSize, byte[] secret, int size, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptEncrypt(IntPtr key, byte[] i, int size, ref Info info, IntPtr iv, int ivSize, byte[] o, int oSize, out int done, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptDecrypt(IntPtr key, byte[] i, int size, ref Info info, IntPtr iv, int ivSize, byte[] o, int oSize, out int done, int flags);
        [DllImport("bcrypt.dll")] static extern int BCryptDestroyKey(IntPtr key);
        static readonly IntPtr provider = Provider();
        static IntPtr Provider() { IntPtr h; Check(BCryptOpenAlgorithmProvider(out h, "AES", null, 0)); Check(BCryptSetProperty(h, "ChainingMode", "ChainingModeGCM", 32, 0)); return h; }
        // The 16-byte tag is at the end of the encrypted text. A changed text fails here.
        public static byte[] Run(bool seal, byte[] key, byte[] nonce, byte[] aad, byte[] text) {
            int size = seal ? text.Length : text.Length - 16; if (size < 0) throw new CryptographicException("Too short.");
            var tag = seal ? new byte[16] : Cut(text, size, 16); var o = new byte[size]; int done; IntPtr k;
            Check(BCryptGenerateSymmetricKey(provider, out k, IntPtr.Zero, 0, key, key.Length, 0));
            GCHandle n = GCHandle.Alloc(nonce, GCHandleType.Pinned), a = GCHandle.Alloc(aad, GCHandleType.Pinned), t = GCHandle.Alloc(tag, GCHandleType.Pinned);
            try {
                var info = new Info { Size = Marshal.SizeOf(typeof(Info)), Version = 1, Nonce = n.AddrOfPinnedObject(), NonceSize = nonce.Length, Aad = a.AddrOfPinnedObject(), AadSize = aad.Length, Tag = t.AddrOfPinnedObject(), TagSize = 16 };
                Check(seal ? BCryptEncrypt(k, text, size, ref info, IntPtr.Zero, 0, o, size, out done, 0) : BCryptDecrypt(k, text, size, ref info, IntPtr.Zero, 0, o, size, out done, 0));
            } finally { n.Free(); a.Free(); t.Free(); BCryptDestroyKey(k); }
            return seal ? Join(o, tag) : o;
        }
    }
}
}
