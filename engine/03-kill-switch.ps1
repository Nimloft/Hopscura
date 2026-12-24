# ============================================================================================
# Kill switch: while it is held, only Obscura, its tunnel and (optionally) the local network can send traffic
# ============================================================================================
# Uses the Windows Filtering Platform directly, so the user's Windows Firewall rules and defaults stay as they are.
# The block is already in place while the VPN is up, so there is no gap when it drops. The filters are not
# persistent: restarting Windows removes them, whatever state Hopscura is in.
function Initialize-KillSwitch {
    if ('HopscuraGate' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
public static class HopscuraGate {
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
'@
}
# Thin wrappers, so tests can stand in for Windows.
function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { Initialize-KillSwitch; [HopscuraGate]::Set($RuleProgram,$Lan,$Rehearse) }
function Clear-KillSwitchFilters {
    Initialize-KillSwitch; [HopscuraGate]::Clear()
    # Windows remembers the lookups that failed during the block, and would keep saying that those sites do not exist.
    try { Clear-DnsClientCache -ErrorAction Stop } catch {}
}
function Get-KillSwitchFilters { Initialize-KillSwitch; [HopscuraGate]::Count() }

# The saved choice. "lan" keeps printers, file shares and casting working while traffic to the internet is blocked.
function Get-KillSwitch {
    $raw = (Get-ItemProperty -LiteralPath $StateKey -Name KillSwitch -ErrorAction SilentlyContinue).KillSwitch
    $saved = if ($raw) { try { $raw | ConvertFrom-Json } catch {} }
    return @{on=($saved.on -eq $true); lan=($saved.lan -ne $false)}
}

function Save-KillSwitch([bool]$On,[bool]$Lan) {
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name KillSwitch -Value (ConvertTo-Json @{on=$On; lan=$Lan} -Compress)
}

# DNS on the local network leaves the VPN, and the kill switch blocks that.
function Test-LocalServers($Servers) {
    return [bool]@($Servers | Where-Object { [string]$_ -match '^(10\.(?!64\.0\.1$)|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.|169\.254\.|f[cd]|fe80:)' }).Count
}
function Assert-DnsAllowed([string]$Provider,$Servers) {
    if (($Provider -eq 'network' -or (Test-LocalServers $Servers)) -and (Get-KillSwitch).on) {
        throw 'The kill switch blocks DNS servers on your own network. Turn it off first, or choose another DNS server.'
    }
}
function Test-LocalDns {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return $false }
    if ($config.provider -eq 'network') { return $true }
    return (Test-LocalServers $config.servers)
}

# Called once connected. Returns what went wrong, or nothing: a failed kill switch must not undo a working connection.
function Use-KillSwitch {
    $choice = Get-KillSwitch
    if (!$choice.on) { return '' }
    try { $null = Set-KillSwitchFilters $choice.lan $false; return '' }
    catch { Write-Warning $_.Exception.Message; return [string]$_.Exception.Message }
}

# off, ready (starts with the next connection), on, or blocking (the VPN is down and traffic is held)
function Get-KillSwitchState([string]$VpnState) {
    $held = (Get-KillSwitchFilters) -gt 0
    if ($held) { if ($VpnState -eq 'connected') { return 'on' }; return 'blocking' }
    if ((Get-KillSwitch).on) { return 'ready' }
    return 'off'
}

function Invoke-KillSwitch([string]$Mode,[bool]$Lan = $true) {
    switch ($Mode) {
        'off' {
            # The setting first, so the monitor cannot put the filters back.
            for ($try=1; ; $try++) {
                try { Save-KillSwitch $false (Get-KillSwitch).lan; Clear-KillSwitchFilters; break }
                catch { if ($try -ge 2) { throw "The kill switch could not be turned off and may still block the internet. Try again, or restart Windows. $($_.Exception.Message)" } }
            }
            $text = 'Kill switch is off. Traffic is no longer blocked.'
        }
        'on' {
            if (!(Test-Path -LiteralPath $RuleProgram)) { throw 'Obscura was not found in its usual folder, so the kill switch could not let it through.' }
            if (Test-LocalDns) { throw 'Your DNS server is on your own network, which the kill switch blocks. Choose another DNS provider first.' }
            $null = Set-KillSwitchFilters $Lan $true
            $before = Get-KillSwitch
            # It may be on already, and only the choice about the local network changes. That counts while traffic is held too.
            $held = $before.on -and (Get-KillSwitchFilters) -gt 0
            $connected = try { (Get-ObscuraState).State -eq 'connected' } catch { if (!$held) { throw }; $false }
            Save-KillSwitch $true $Lan
            if ($connected -or $held) {
                # Windows changes all filters or none, so after a refusal the earlier ones still work.
                try { $null = Set-KillSwitchFilters $Lan $false }
                catch { Save-KillSwitch $before.on $(if ($before.on) { $before.lan } else { $Lan }); throw }
                $text = if ($connected) { 'Kill switch is on.' } else { 'Kill switch is on, and blocks the internet until the VPN is back.' }
            } else { $text = 'Kill switch is ready. It starts when Obscura connects.' }
        }
        'test' { $text = "Windows accepted all $(Set-KillSwitchFilters $Lan $true) filters. Nothing was changed." }
        'status' {
            $vpn = try { (Get-ObscuraState).State } catch { 'unknown' }
            $text = "Kill switch: $(Get-KillSwitchState $vpn)"
        }
        default { throw 'Unknown kill switch action.' }
    }
    Write-Host $text
    Write-Status 'killswitch' @{text=$text; on=(Get-KillSwitch).on}
}

