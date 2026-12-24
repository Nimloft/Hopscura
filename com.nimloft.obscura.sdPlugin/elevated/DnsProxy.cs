// Runs dnsproxy (github.com/AdguardTeam/dnsproxy) for Hopscura's DNS task, so that Windows can use DNS over QUIC and HTTP/3.
// The task compiles this file with the C# compiler of Windows (C# 5) and runs it as SYSTEM.
//  - dnsproxy may only talk to this PC and to a VPN adapter. The filters are there before it starts, and only concern dnsproxy.
//  - It runs as Local Service without any extra rights, because it reads what comes from the internet.
//  - Hopscura's own listener (DnsRelay.cs, compiled together with this file) stands between Windows and dnsproxy. See AskAliasAgain there.
//  - It ends when the task ends, however that happens, so it can never run without the filters.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Hopscura {
public static class DnsProxy {
    [StructLayout(LayoutKind.Sequential)] struct Display { public IntPtr Name, About; }
    [StructLayout(LayoutKind.Sequential)] struct Blob { public uint Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Type; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Action { public uint Type; public Guid Callout; }
    [StructLayout(LayoutKind.Sequential)] struct Condition { public Guid Field; public uint Match; public Value Is; }
    [StructLayout(LayoutKind.Sequential)] struct Session { public Guid Key; public Display Text; public uint Flags, Wait, Process; public IntPtr Sid, User; public int Kernel; }
    [StructLayout(LayoutKind.Sequential)] struct Sublayer {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public ushort Weight; }
    [StructLayout(LayoutKind.Sequential)] struct Filter {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public Guid Layer, Sublayer;
        public Value Weight; public uint Count; public IntPtr Conditions; public Action Do; public ulong ContextA, ContextB;
        public IntPtr Reserved; public ulong Id; public Value Effective; }
    [StructLayout(LayoutKind.Sequential)] struct Startup {
        public int Size; public IntPtr A, Desktop, Title; public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags; public short Show, B; public IntPtr C, In, Out, Error; }
    [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmEngineOpen0(string server, uint auth, IntPtr id, ref Session session, out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer sublayer, IntPtr security);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr id);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr security, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] data, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LogonUserW(string user, string domain, string password, int kind, int provider, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool CreateRestrictedToken(IntPtr token, uint flags, uint a, IntPtr b, uint c, IntPtr d, uint e, IntPtr f, out IntPtr limited);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessAsUserW(IntPtr token, string program, StringBuilder line,
        IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref Startup startup, out Started started);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string program, StringBuilder line,
        IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref Startup startup, out Started started);

    static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"), Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    static readonly Guid App = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"), Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");
    static readonly Guid InterfaceType = new Guid("daf8cd14-e09e-4c93-a5ae-c5c13b73ffca");
    const uint Vpn = 53;                            // The type of Obscura's adapter, as in the kill switch.

    static IntPtr process, job, engine; static string guarded = "";
    // Tests only, which have no administrator rights: start as the current user and without the filters.
    public static bool Testing;

    static void Check(uint code, string what) { if (code != 0) throw new Win32Exception(unchecked((int)code), "dnsproxy, " + what + ": 0x" + code.ToString("x8")); }
    static void Check(bool worked, string what) { if (!worked) { int code = Marshal.GetLastWin32Error(); throw new Win32Exception(code, "dnsproxy, " + what + ": " + code); } }

    // This process and everything it starts belong to one job. Windows ends them all when this process is gone.
    static void Bind() {
        if (job != IntPtr.Zero) return;
        IntPtr made = CreateJobObject(IntPtr.Zero, IntPtr.Zero); Check(made != IntPtr.Zero, "job");
        var limits = new byte[IntPtr.Size == 8 ? 144 : 112]; BitConverter.GetBytes(0x2000).CopyTo(limits, 16);   // KILL_ON_JOB_CLOSE
        Check(SetInformationJobObject(made, 9, limits, limits.Length), "job limits");
        Check(AssignProcessToJobObject(made, GetCurrentProcess()), "joining the job"); job = made;
    }
    // Only for this program: allow this PC and VPN adapters, block everything else. Windows removes it when this process ends.
    static void Guard(string program) {
        if (guarded == program) return;
        if (guarded != "") throw new InvalidOperationException("dnsproxy is guarded already");
        IntPtr open, app, name = Marshal.StringToHGlobalUni("Hopscura DNS, only through the VPN");
        var session = new Session { Flags = 1 };    // Dynamic
        Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, ref session, out open), "opening the filter engine");
        try {
            Check(FwpmGetAppIdFromFileName0(program, out app), "finding the program");
            Check(FwpmTransactionBegin0(open, 0), "starting");
            var group = new Sublayer { Key = Guid.NewGuid(), Text = new Display { Name = name }, Weight = 0xfffe };
            Check(FwpmSubLayerAdd0(open, ref group, IntPtr.Zero), "adding the filter group");
            var mine = new Condition { Field = App, Is = new Value { Type = 12, Data = app } };
            foreach (Guid layer in new[] { Connect4, Connect6 }) {
                Add(open, group.Key, name, layer, false, mine);
                Add(open, group.Key, name, layer, true, mine, new Condition { Field = Flags, Match = 6, Is = new Value { Type = 3, Data = new IntPtr(1) } });
                Add(open, group.Key, name, layer, true, mine, new Condition { Field = InterfaceType, Is = new Value { Type = 3, Data = new IntPtr(Vpn) } });
            }
            Check(FwpmTransactionCommit0(open), "applying");
        } catch { FwpmEngineClose0(open); throw; }
        engine = open; guarded = program;           // Stays open, because the filters live as long as it does.
    }
    static void Add(IntPtr open, Guid group, IntPtr name, Guid layer, bool allow, params Condition[] when) {
        int size = Marshal.SizeOf(typeof(Condition)); IntPtr list = Marshal.AllocHGlobal(size * when.Length); ulong id;
        try {
            for (int i = 0; i < when.Length; i++) Marshal.StructureToPtr(when[i], IntPtr.Add(list, i * size), false);
            var f = new Filter { Text = new Display { Name = name }, Layer = layer, Sublayer = group, Weight = new Value { Type = 1, Data = new IntPtr(allow ? 15 : 0) },
                Count = (uint)when.Length, Conditions = list, Do = new Action { Type = allow ? 0x1002u : 0x1001u } };
            Check(FwpmFilterAdd0(open, ref f, IntPtr.Zero, out id), "adding a filter");
        } finally { Marshal.FreeHGlobal(list); }
    }

    // A DNS stamp (dnscrypt.info/stamps-specifications): the server's address and name in one, so dnsproxy never has to look a name up.
    public static string Stamp(string via, string ip, string name, string path) {
        var b = new List<byte> { (byte)(via == "quic" ? 4 : via == "tls" ? 3 : 2) }; b.AddRange(new byte[8]);
        Action<string> text = s => { byte[] t = Encoding.ASCII.GetBytes(s); if (t.Length > 127) throw new ArgumentException("Too long for a stamp"); b.Add((byte)t.Length); b.AddRange(t); };
        text(ip.Contains(":") ? "[" + ip + "]" : ip); b.Add(0); text(name); if (via == "https") text(path);
        return "sdns://" + Convert.ToBase64String(b.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
    // quic: DNS over QUIC, with DNS over HTTPS to the same provider when that does not answer. https: HTTP/3 where that is quicker, else HTTP/2 or 1.1.
    // tls: DNS over TLS. "name" is the provider's name for QUIC and TLS, "host" and "path" its address for HTTPS.
    public static string Arguments(string listen, int port, string[] servers, string via, string name, string host, string path) {
        if (via != "quic" && via != "https" && via != "tls") throw new ArgumentException("Unknown way");
        var a = new StringBuilder("-l " + IPAddress.Parse(listen) + " -p " + port + " --hosts-file-enabled=false --timeout=2s --http3");
        foreach (string s in servers) {
            string ip = IPAddress.Parse(s).ToString();
            a.Append(" -u ").Append(Stamp(via, ip, via == "https" ? host : name, path));
            if (via == "quic") a.Append(" -f ").Append(Stamp("https", ip, host, path));
        }
        return a.ToString();
    }
    // Asks dnsproxy itself. Windows' own lookup functions follow the VPN's DNS rule instead, whichever server they are told to ask.
    // A name that does not exist still proves that the provider answered.
    public static bool Answers(string name, string listen, int port, int ms) {
        var q = new List<byte>(Guid.NewGuid().ToByteArray()); q.RemoveRange(2, 14); q.AddRange(new byte[] { 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        foreach (string label in name.Split('.')) { q.Add((byte)label.Length); q.AddRange(Encoding.ASCII.GetBytes(label)); }
        q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
        try {
            using (var udp = new UdpClient(AddressFamily.InterNetwork)) {
                udp.Client.ReceiveTimeout = ms; udp.Connect(IPAddress.Parse(listen), port); udp.Send(q.ToArray(), q.Count);
                IPEndPoint from = null; byte[] r = udp.Receive(ref from);
                return r.Length >= 12 && r[0] == q[0] && r[1] == q[1] && (r[2] & 0x80) != 0 && ((r[3] & 15) == 0 || (r[3] & 15) == 3);
            }
        } catch (SocketException) { return false; }
    }

    // Otherwise another program would answer instead. The task before this one can need a moment to let go of it.
    static void WaitForAddress(IPAddress listen, int port) {
        for (int i = 0; ; i++) {
            try {
                using (var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                using (var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) {
                    udp.ExclusiveAddressUse = true; udp.Bind(new IPEndPoint(listen, port));
                    tcp.ExclusiveAddressUse = true; tcp.Bind(new IPEndPoint(listen, port)); return;
                }
            } catch (SocketException) { if (i == 30) throw new IOException("dnsproxy's address is in use"); Thread.Sleep(100); }
        }
    }

    // Passes one lookup on to dnsproxy. A long answer comes over TCP.
    static int inner; static IPAddress at; static bool listening;
    static byte[] Ask(byte[] query) {
        using (var udp = new UdpClient(AddressFamily.InterNetwork)) {
            udp.Client.ReceiveTimeout = 9000; udp.Connect(at, inner); udp.Send(query, query.Length);
            IPEndPoint from = null; byte[] r;
            do r = udp.Receive(ref from); while (r.Length < 12 || r[0] != query[0] || r[1] != query[1]);
            if ((r[2] & 2) == 0) return r;
        }
        using (var tcp = new TcpClient(AddressFamily.InterNetwork)) {
            tcp.ReceiveTimeout = tcp.SendTimeout = 9000; tcp.Connect(at, inner); var s = tcp.GetStream();
            var frame = new byte[query.Length + 2]; frame[0] = (byte)(query.Length >> 8); frame[1] = (byte)query.Length; query.CopyTo(frame, 2); s.Write(frame, 0, frame.Length);
            var head = Read(s, 2); var r = Read(s, head[0] << 8 | head[1]);
            if (r.Length < 12 || r[0] != query[0] || r[1] != query[1]) throw new IOException("Unexpected answer"); return r;
        }
    }
    static byte[] Read(Stream s, int size) {
        var b = new byte[size]; int done = 0;
        while (done < size) { int n = s.Read(b, done, size - done); if (n <= 0) throw new EndOfStreamException(); done += n; }
        return b;
    }
    static int FreePort(IPAddress a) { var l = new TcpListener(a, 0); l.Start(); try { return ((IPEndPoint)l.LocalEndpoint).Port; } finally { l.Stop(); } }

    public static bool Running { get { return process != IntPtr.Zero && WaitForSingleObject(process, 0) == 258; } }
    public static void Stop() {
        if (process == IntPtr.Zero) return;
        TerminateProcess(process, 0); WaitForSingleObject(process, 3000); CloseHandle(process); process = IntPtr.Zero;
    }
    // Returns once it listens. Anything that goes wrong is thrown, and nothing is left running then.
    public static void Start(string program, string listen, int port, string[] servers, string via, string name, string host, string path) {
        if (!IPAddress.IsLoopback(IPAddress.Parse(listen))) throw new ArgumentException("Only this PC may ask");
        // The listener stays for as long as the task runs. Only dnsproxy behind it is started again.
        Stop(); at = IPAddress.Parse(listen); if (!listening) WaitForAddress(at, port);
        Bind(); if (!Testing) Guard(program); inner = FreePort(at);
        var line = new StringBuilder("\"" + program + "\" " + Arguments(listen, inner, servers, via, name, host, path));
        var how = new Startup { Size = Marshal.SizeOf(typeof(Startup)) }; Started started; string folder = Environment.SystemDirectory;
        const uint NoWindow = 0x08000000;
        if (Testing) Check(CreateProcessW(program, line, IntPtr.Zero, IntPtr.Zero, false, NoWindow, IntPtr.Zero, folder, ref how, out started), "starting it");
        else {
            IntPtr token, limited;
            Check(LogonUserW("LOCAL SERVICE", "NT AUTHORITY", null, 5, 0, out token), "signing in as Local Service");
            try {
                Check(CreateRestrictedToken(token, 1, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out limited), "removing its rights");   // DISABLE_MAX_PRIVILEGE
                try { Check(CreateProcessAsUserW(limited, program, line, IntPtr.Zero, IntPtr.Zero, false, NoWindow, IntPtr.Zero, folder, ref how, out started), "starting it"); }
                finally { CloseHandle(limited); }
            } finally { CloseHandle(token); }
        }
        CloseHandle(started.Thread); process = started.Process;
        for (int i = 0; i < 100 && Running; i++) {
            try { using (var c = new TcpClient()) { c.Connect(at, inner); }
                if (Running) { if (!listening) { DnsRelay.Listen(listen, port, Ask); listening = true; } return; } } catch (SocketException) { }
            Thread.Sleep(50);
        }
        bool alive = Running; Stop(); throw new IOException(alive ? "dnsproxy does not answer" : "dnsproxy stopped at once");
    }
}
}
