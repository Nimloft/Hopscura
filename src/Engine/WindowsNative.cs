using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Hopscura {

// The kill switch. Uses the Windows Filtering Platform directly, so the person's Windows Firewall rules and defaults stay as they are.
// The block is already in place while the VPN is up, so there is no gap when it drops. The filters are not persistent: restarting
// Windows removes them, whatever state Hopscura is in.
public static class KillGate {
    [StructLayout(LayoutKind.Sequential)] struct Display { public IntPtr Name, About; }
    [StructLayout(LayoutKind.Sequential)] struct Blob { public uint Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Type; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Action { public uint Type; public Guid Callout; }
    [StructLayout(LayoutKind.Sequential)] struct Condition { public Guid Field; public uint Match; public Value Is; }
    [StructLayout(LayoutKind.Sequential)] struct Sublayer {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public ushort Weight; }
    [StructLayout(LayoutKind.Sequential)] struct Filter {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public Guid Layer, Sublayer;
        public Value Weight; public uint Count; public IntPtr Conditions; public Action Do; public ulong ContextA, ContextB;
        public IntPtr Reserved; public ulong Id; public Value Effective; }
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmEngineOpen0(string server, uint auth, IntPtr id, IntPtr session, out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionAbort0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer sublayer, IntPtr security);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterGetByKey0(IntPtr engine, ref Guid key, out IntPtr filter);
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr id);
    [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr memory);

    const uint FilterMissing = 0x80320003, SublayerMissing = 0x80320007, Block = 0x1001, Permit = 0x1002;
    const uint U8 = 1, U16 = 2, U32 = 3, BlobType = 12, Net4 = 0x100, Net6 = 0x101, Equal = 0, AllSet = 6;
    public const int MaxFilters = 100;
    static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"), Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    static readonly Guid Accept4 = new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650"), Accept6 = new Guid("a3b42c97-9f04-4672-b87e-cee9c483257f");
    static readonly Guid App = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"), Remote = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7"), RemotePort = new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b"), Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");
    static readonly Guid InterfaceType = new Guid("daf8cd14-e09e-4c93-a5ae-c5c13b73ffca");
    static Guid KeyOf(int n) { return new Guid(0x6d0b6a54, 0x7b1f, 0x4c0e, 0x9d, 0x2a, 0x48, 0x6f, 0x70, 0x73, 0, (byte)n); }

    // One line of the rule list. The highest weight that matches decides.
    public sealed class Rule {
        public string Name; public bool V6, Allow; public int Weight; public Guid Layer;
        public List<object[]> When = new List<object[]>();
        public Rule Is(Guid field, uint match, uint type, object value) { When.Add(new object[] { field, match, type, value }); return this; }
        public override string ToString() { return Weight + (Allow ? " allow " : " block ") + Name + (V6 ? " IPv6" : " IPv4"); }
    }
    // The whole policy as data, so tests can read it without touching Windows.
    public static List<Rule> Rules(bool lan) {
        var all = new List<Rule>();
        foreach (bool v6 in new[] { false, true }) foreach (bool incoming in new[] { false, true }) {
            Guid layer = incoming ? (v6 ? Accept6 : Accept4) : (v6 ? Connect6 : Connect4);
            Func<string, bool, int, Rule> add = (name, allow, weight) => {
                var r = new Rule { Name = name, Allow = allow, Weight = weight, V6 = v6, Layer = layer }; all.Add(r); return r; };
            add("everything else", false, 0);
            add("this PC", true, 15).Is(Flags, AllSet, U32, 1u);
            add("Obscura", true, 15).Is(App, Equal, BlobType, null);
            // Obscura's adapter. Matching its type, not its id, survives Obscura creating the adapter again. A tunnel made by
            // another program matches too, but that program's own traffic to the internet is still blocked.
            add("VPN tunnel", true, 15).Is(InterfaceType, Equal, U32, 53u);
            add("DHCP", true, 14).Is(Protocol, Equal, U8, (byte)17).Is(LocalPort, Equal, U16, (ushort)(v6 ? 546 : 68)).Is(RemotePort, Equal, U16, (ushort)(v6 ? 547 : 67));
            if (v6) { var r = add("neighbour discovery", true, 14).Is(Protocol, Equal, U8, (byte)58); foreach (ushort t in new ushort[] { 133, 134, 135, 136, 137 }) r.Is(LocalPort, Equal, U16, t); }
            if (!lan) continue;
            // Lookups sent to a router would leave the VPN, so they stay blocked when the local network is allowed.
            foreach (ushort port in new ushort[] { 53, 853 }) add("DNS on the local network", false, 12).Is(RemotePort, Equal, U16, port);
            var near = add("local network", true, 10);
            foreach (string net in v6 ? new[] { "fe80::/10", "fc00::/7", "ff00::/8" } : new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/4", "255.255.255.255/32" })
                near.Is(Remote, Equal, v6 ? Net6 : Net4, net);
        }
        return all;
    }

    static void Check(uint code, string what) { if (code != 0) throw new Win32Exception(unchecked((int)code), "Kill switch, " + what + ": 0x" + code.ToString("x8")); }
    static IntPtr Open() { IntPtr e; Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, IntPtr.Zero, out e), "opening the filter engine"); return e; }
    static IntPtr Keep(List<IntPtr> memory, int size) { IntPtr p = Marshal.AllocHGlobal(size); memory.Add(p); return p; }
    static Value Make(uint type, object value, IntPtr app, List<IntPtr> memory) {
        var v = new Value { Type = type };
        if (type == BlobType) v.Data = app;
        else if (type == Net4 || type == Net6) {
            string[] net = ((string)value).Split('/'); byte[] ip = IPAddress.Parse(net[0]).GetAddressBytes(); int bits = int.Parse(net[1]);
            v.Data = Keep(memory, 20);
            if (type == Net6) { Marshal.Copy(ip, 0, v.Data, 16); Marshal.WriteByte(v.Data, 16, (byte)bits); }
            else {
                Array.Reverse(ip); Marshal.Copy(ip, 0, v.Data, 4);
                Marshal.WriteInt32(v.Data, 4, unchecked((int)(bits == 0 ? 0 : uint.MaxValue << (32 - bits))));
            }
        } else v.Data = new IntPtr(Convert.ToInt64(value));
        return v;
    }
    static void Remove(IntPtr engine) {
        for (int n = 1; n <= MaxFilters; n++) { Guid k = KeyOf(n); uint code = FwpmFilterDeleteByKey0(engine, ref k); if (code != FilterMissing) Check(code, "removing a filter"); }
        Guid s = KeyOf(0); uint done = FwpmSubLayerDeleteByKey0(engine, ref s); if (done != SublayerMissing) Check(done, "removing the filter group");
    }
    // All or nothing: Windows applies the whole transaction at once. With "rehearse" it is built, checked and thrown away.
    public static int Set(string program, bool lan, bool rehearse) {
        IntPtr engine = Open(), app = IntPtr.Zero, name = Marshal.StringToHGlobalUni("Hopscura kill switch");
        var memory = new List<IntPtr>(); bool open = false; int count = 0;
        try {
            Check(FwpmGetAppIdFromFileName0(program, out app), "finding Obscura");
            Check(FwpmTransactionBegin0(engine, 0), "starting"); open = true;
            Remove(engine);
            var group = new Sublayer { Key = KeyOf(0), Text = new Display { Name = name }, Weight = 0xffff };
            Check(FwpmSubLayerAdd0(engine, ref group, IntPtr.Zero), "adding the filter group");
            foreach (var rule in Rules(lan)) {
                int size = Marshal.SizeOf(typeof(Condition)); IntPtr list = Keep(memory, Math.Max(1, rule.When.Count) * size);
                for (int i = 0; i < rule.When.Count; i++) {
                    object[] w = rule.When[i];
                    Marshal.StructureToPtr(new Condition { Field = (Guid)w[0], Match = (uint)w[1], Is = Make((uint)w[2], w[3], app, memory) }, IntPtr.Add(list, i * size), false);
                }
                ulong id;
                var f = new Filter { Key = KeyOf(++count), Text = new Display { Name = name }, Layer = rule.Layer, Sublayer = KeyOf(0),
                    Weight = new Value { Type = U8, Data = new IntPtr(rule.Weight) }, Count = (uint)rule.When.Count, Conditions = list,
                    Do = new Action { Type = rule.Allow ? Permit : Block } };
                Check(FwpmFilterAdd0(engine, ref f, IntPtr.Zero, out id), "adding '" + rule + "'");
            }
            if (!rehearse) { Check(FwpmTransactionCommit0(engine), "applying"); open = false; }
            return count;
        } finally {
            if (open) FwpmTransactionAbort0(engine);
            FwpmEngineClose0(engine);
            if (app != IntPtr.Zero) FwpmFreeMemory0(ref app);
            Marshal.FreeHGlobal(name); foreach (IntPtr p in memory) Marshal.FreeHGlobal(p);
        }
    }
    public static void Clear() {
        IntPtr engine = Open(); bool open = false;
        try { Check(FwpmTransactionBegin0(engine, 0), "starting"); open = true; Remove(engine); Check(FwpmTransactionCommit0(engine), "removing"); open = false; }
        finally { if (open) FwpmTransactionAbort0(engine); FwpmEngineClose0(engine); }
    }
    // How many of the filters exist.
    public static int Count() {
        IntPtr engine = Open(); int found = 0;
        try {
            for (int n = 1; n <= MaxFilters; n++) {
                Guid k = KeyOf(n); IntPtr f; uint code = FwpmFilterGetByKey0(engine, ref k, out f);
                if (code == FilterMissing) break;
                Check(code, "reading"); FwpmFreeMemory0(ref f); found++;
            }
            return found;
        } finally { FwpmEngineClose0(engine); }
    }
    public static string Sizes() { return Marshal.SizeOf(typeof(Filter)) + "," + Marshal.SizeOf(typeof(Condition)) + "," + Marshal.SizeOf(typeof(Sublayer)); }
}

// Open connections. Windows keeps one on the adapter it started on, so it would stay outside the VPN until its program closes it.
public static class Tcp {
[StructLayout(LayoutKind.Sequential)] public struct Row { public uint State, LocalAddress, LocalPort, RemoteAddress, RemotePort; }
[DllImport("iphlpapi.dll")] static extern uint SetTcpEntry(ref Row row);
static uint Address(string text) { return System.BitConverter.ToUInt32(System.Net.IPAddress.Parse(text).GetAddressBytes(), 0); }
static uint Port(int port) { return (uint)(((port & 255) << 8) | (port >> 8)); }
public static uint Close(string local, int localPort, string remote, int remotePort) {
    var row = new Row { State = 12, LocalAddress = Address(local), LocalPort = Port(localPort), RemoteAddress = Address(remote), RemotePort = Port(remotePort) };
    return SetTcpEntry(ref row);
}
public class Connection { public string LocalAddress, RemoteAddress, State; public int LocalPort, RemotePort, OwningProcess; }
[DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int kind, uint reserved);
static readonly string[] States = { "", "Closed", "Listen", "SynSent", "SynReceived", "Established", "FinWait1", "FinWait2", "CloseWait", "Closing", "LastAck", "TimeWait", "DeleteTCB" };
static string Text(int address) { return new System.Net.IPAddress(System.BitConverter.GetBytes(address)).ToString(); }
static int Number(int port) { return ((port & 255) << 8) | ((port >> 8) & 255); }
public static Connection[] List() {
    int size = 0; uint code = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5, 0);
    // The list can grow between the two calls.
    for (int attempt = 0; attempt < 5 && code == 122; attempt++) {
        size += 4096; IntPtr table = Marshal.AllocHGlobal(size);
        try {
            code = GetExtendedTcpTable(table, ref size, false, 2, 5, 0);
            if (code != 0) continue;
            var all = new Connection[Marshal.ReadInt32(table)];
            for (int i = 0; i < all.Length; i++) {
                int at = 4 + i * 24, state = Marshal.ReadInt32(table, at);
                all[i] = new Connection { State = state > 0 && state < States.Length ? States[state] : "", LocalAddress = Text(Marshal.ReadInt32(table, at + 4)), LocalPort = Number(Marshal.ReadInt32(table, at + 8)),
                    RemoteAddress = Text(Marshal.ReadInt32(table, at + 12)), RemotePort = Number(Marshal.ReadInt32(table, at + 16)), OwningProcess = Marshal.ReadInt32(table, at + 20) };
            }
            return all;
        } finally { Marshal.FreeHGlobal(table); }
    }
    throw new System.ComponentModel.Win32Exception((int)code);
}
}

// ICMP from a chosen source address. Windows sends a packet out of the adapter that owns its source address, so binding to the
// physical adapter measures your own line even while Obscura is connected.
public static class Icmp {
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern IntPtr IcmpCreateFile();
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern bool IcmpCloseHandle(IntPtr handle);
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint IcmpSendEcho2Ex(IntPtr handle, IntPtr evt,
        IntPtr apc, IntPtr ctx, uint source, uint destination, byte[] data, ushort size, IntPtr options,
        IntPtr reply, uint replySize, uint timeout);
    static uint ToAddress(string ip) { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }
    public static int[] Ping(string source, string[] targets, int timeoutMs, int parallel) {
        int[] result = new int[targets.Length];
        uint from = string.IsNullOrEmpty(source) ? 0u : ToAddress(source);
        ParallelOptions options = new ParallelOptions();
        options.MaxDegreeOfParallelism = parallel;
        // Each ping keeps a thread waiting, and Windows adds threads only slowly by itself.
        int threads, io;
        System.Threading.ThreadPool.GetMinThreads(out threads, out io);
        if (threads < parallel) { System.Threading.ThreadPool.SetMinThreads(parallel, io); }
        Parallel.For(0, targets.Length, options, () => IcmpCreateFile(), (i, state, handle) => {
            result[i] = -1;
            IntPtr reply = Marshal.AllocHGlobal(512);
            try {
                byte[] data = new byte[32];
                uint count = IcmpSendEcho2Ex(handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, from,
                    ToAddress(targets[i]), data, (ushort)data.Length, IntPtr.Zero, reply, 512, (uint)timeoutMs);
                if (count > 0 && Marshal.ReadInt32(reply, 4) == 0) { result[i] = Marshal.ReadInt32(reply, 8); }
            } finally { Marshal.FreeHGlobal(reply); }
            return handle;
        }, handle => IcmpCloseHandle(handle));
        return result;
    }
}
}
