# ============================================================================================
# Obscura settings
# ============================================================================================
# The app's names for Obscura's own switches.
function Get-ObscuraFlags { @{padding='quicFramePadding'; smallMtu='forceSmallMtu'; tcp='tcpTlsTunnel'; quantum='postQuantumTunnel'} }

# What the app may show. Never the account number: this ends up in a file any program of the user can read.
function Get-ObscuraOptions($Status) {
    $flags = Get-ObscuraFlags
    $known = @($Status.featureFlagKeys)
    $out = @{autoConnect=[bool]$Status.autoConnect; signedIn=[bool]$Status.accountId; lan=(Get-LanAccess)}
    $changed = Get-KeyChanged
    if ($changed) { $out.keyAt = $changed }
    foreach ($k in $flags.Keys) { if ($known -contains $flags[$k]) { $out[$k] = [bool]$Status.featureFlags.($flags[$k]) } }
    $info = $Status.account.account_info
    if ($info) {
        $out.active = [bool]$info.active
        if ($info.current_expiry) { $out.until = 1000*[long]$info.current_expiry }
        if ($info.auto_renews) { $out.renews = 1000*[long]$info.auto_renews }
    }
    return $out
}

# Only the official app refreshes the subscription date, so ask once a day in case it is closed.
function Update-ObscuraAccount($Status,[datetime]$LastTry) {
    if (!$Status.accountId -or ((Get-Date)-$LastTry).TotalHours -lt 1) { return $false }
    if ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()-[long]$Status.account.last_updated_sec -lt 86400) { return $false }
    try { $null = Invoke-ObscuraService @{apiGetAccountInfo=@{}} 5000 } catch {}
    return $true
}

# ---- The WireGuard key
# A new key is used from the next connection. Obscura registers it then and removes the old one, so it takes no extra
# device slot, and the connection in use is left alone. Obscura itself changes the key every 30 days.
function Get-KeyChanged { [long](Get-ItemProperty -LiteralPath $StateKey -Name KeyChanged -ErrorAction SilentlyContinue).KeyChanged }
function Reset-WireGuardKey {
    $null = Invoke-ObscuraService @{rotateWgKey=@{}}
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name KeyChanged -Value ([string][DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
}
# Before connecting. The setting is 'daily' or 'connect'. A test of several exits is one connection and uses one key.
# -Idle: from the monitor, so a daily change also reaches connections the official app makes.
function Update-WireGuardKey([switch]$Idle) {
    $when = Read-LocalText 'KeyChange'
    if ($when -eq 'connect') { if ($Idle -or $script:KeyFresh) { return } }
    elseif ($when -eq 'daily') {
        $age = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - (Get-KeyChanged)
        if ($age -ge 0 -and $age -lt 86400000) { return }
    } else { return }
    # An old key is better than no connection.
    try { Reset-WireGuardKey; $script:KeyFresh = $true } catch { Write-Warning "The WireGuard key was not changed: $($_.Exception.Message)" }
}

# ---- Connections opened before the VPN
# Windows keeps an open connection on the adapter it started on, so it would stay outside the VPN until its program
# closes it. Closing it makes the program connect again, now through the tunnel. Windows can only do this for IPv4 TCP.
# The kill switch also stops the rest.
function Select-OutsideConnection($Connections,[string]$Address,[hashtable]$Programs) {
    foreach ($c in $Connections) {
        if ([string]$c.LocalAddress -ne $Address -or [string]$c.State -notin 'Established','SynSent','SynReceived','CloseWait') { continue }
        # Printers, shares and other private addresses are meant to stay outside.
        if ([string]$c.RemoteAddress -match '^(0|10|127|169\.254|192\.168|172\.(1[6-9]|2[0-9]|3[01])|100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])|22[4-9]|2[3-5][0-9])\.') { continue }
        # Obscura's own connection is the tunnel. A program that cannot be named might be it.
        $name = $Programs[[int]$c.OwningProcess]
        if (!$name -or $name -eq 'obscura') { continue }
        $c
    }
}
function Close-OutsideConnection {
    try {
        $address = (Get-PhysicalAdapter).IP
        if (!$address) { return }
        $programs = @{}
        foreach ($process in Get-Process) { $programs[[int]$process.Id] = [string]$process.ProcessName }
        $old = @(Select-OutsideConnection (Get-OpenConnection) $address $programs)
        if (!$old.Count) { return }
        $closed = @($old | Where-Object { (Close-Connection $_) -eq 0 }).Count
        Write-Host "Closed $closed of $($old.Count) connections that were open outside the VPN."
    } catch { Write-Warning "Connections opened before the VPN may still be outside it: $($_.Exception.Message)" }
}
# While Obscura connects: gets ready what is needed right after it, because loading that takes Windows about a second.
function Initialize-NextStep {
    try { Initialize-Tcp; $null = Get-PhysicalAdapter; if ((Get-KillSwitch).on) { Initialize-KillSwitch } } catch {}
}
# Asked from Windows directly: Get-NetTCPConnection takes about a second.
function Get-OpenConnection { Initialize-Tcp; [Hopscura.Tcp]::List() }
function Close-Connection($Connection) {
    Initialize-Tcp
    [Hopscura.Tcp]::Close($Connection.LocalAddress,$Connection.LocalPort,$Connection.RemoteAddress,$Connection.RemotePort)
}
function Initialize-Tcp {
    if (!('Hopscura.Tcp' -as [type])) {
        Add-Type -Namespace Hopscura -Name Tcp -MemberDefinition @'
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
'@
    }
}

# ---- Local networks behind the router
# Windows sends the network this PC is on past the VPN by itself. Every other private range goes into the tunnel.
# Obscura has a setting for this, but on Windows it does nothing, so Hopscura adds the routes. They are wider than the
# tunnel's own address and its DNS server, so those stay inside. Windows forgets them on a restart.
function Get-LanAccess { (Get-ItemProperty -LiteralPath $StateKey -Name LanAccess -ErrorAction SilentlyContinue).LanAccess -eq '1' }
function Sync-LanRoutes([bool]$Connected) {
    $ranges = '10.0.0.0/8','172.16.0.0/12','192.168.0.0/16'
    $mark = 4711                                 # The metric says which routes are ours.
    $router = if ($Connected -and (Get-LanAccess)) { Get-PhysicalAdapter }
    if ($router -and (!$router.Hop -or $router.Hop -eq '0.0.0.0')) { $router = $null }
    $there = @(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix $ranges -PolicyStore ActiveStore -ErrorAction SilentlyContinue)
    $kept = @(foreach ($route in $there) {
        if ($route.RouteMetric -eq $mark -and !($router -and $route.ifIndex -eq $router.Index -and $route.NextHop -eq $router.Hop)) {
            Remove-NetRoute -DestinationPrefix $route.DestinationPrefix -InterfaceIndex $route.ifIndex -NextHop $route.NextHop -PolicyStore ActiveStore -Confirm:$false -ErrorAction Stop
        } else { $route.DestinationPrefix }      # Including one somebody else made: theirs wins.
    })
    if (!$router) { return }
    foreach ($range in $ranges) {
        if ($range -in $kept) { continue }
        $null = New-NetRoute -DestinationPrefix $range -InterfaceIndex $router.Index -NextHop $router.Hop -RouteMetric $mark -PolicyStore ActiveStore -ErrorAction Stop
    }
}

function Invoke-ObscuraSetting([string]$Name,[bool]$On) {
    $flags = Get-ObscuraFlags
    if ($Name -eq 'reconnect') {
        $before = Get-ObscuraState
        if ($before.State -ne 'connected') { throw 'Obscura is not connected. Your settings apply when it connects.' }
        Write-Status 'connecting' @{server=[string]$before.Exit.provider_id; city=[string]$before.Exit.city_name}
        $s = Invoke-ObscuraReconnect | Select-Object -Last 1
        $script:KeyFresh = $false
        Write-Status 'connected' @{killError=(Use-KillSwitch); exit=[string]$s.Exit.id; server=[string]$s.Exit.provider_id
            city=[string]$s.Exit.city_name; country=([string]$s.Exit.country_code).ToUpperInvariant()}
        return
    }
    if ($Name -eq 'rotateKey') {
        Reset-WireGuardKey
        $text = 'WireGuard key rotated. The new one is used from the next connection.'
    } elseif ($Name -eq 'lan') {
        if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
        Set-ItemProperty -LiteralPath $StateKey -Name LanAccess -Value ([string][int]$On)
        Sync-LanRoutes ((Get-ObscuraState).State -eq 'connected')
        $text = if ($On) { 'Local networks behind your router go outside the VPN while you are connected.' } else { 'Only your own network is reachable outside the VPN.' }
        if ($On -and (Get-KillSwitch).on -and !(Get-KillSwitch).lan) { $text += ' The kill switch still blocks them, because it is set to block the local network.' }
    } elseif ($Name -eq 'autoConnect') {
        $null = Invoke-ObscuraService @{setAutoConnect=@{enable=$On}}
        $text = "Obscura app: connect when it opens is $(if ($On) { 'on' } else { 'off' })."
    } else {
        $label = @{padding='Packet padding'; smallMtu='Small MTU compatibility'; tcp='TCP/TLS tunnel'; quantum='Post-quantum tunnel'}[$Name]
        if (!$label) { throw 'Unknown Obscura setting.' }
        # Obscura ignores a name it does not know, so check that it does, and that the change was kept.
        if (@((Get-ObscuraStatus).featureFlagKeys) -notcontains $flags[$Name]) { throw 'This version of Obscura does not have that setting. Update Obscura.' }
        $null = Invoke-ObscuraService @{setFeatureFlag=@{flag=$flags[$Name]; active=$On}}
        $now = Get-ObscuraStatus
        if ([bool]$now.featureFlags.($flags[$Name]) -ne $On) { throw 'Obscura did not keep the change.' }
        $text = "$label is $(if ($On) { 'on' } else { 'off' })$(if (!$now.vpnStatus.PSObject.Properties['disconnected']) { '. Reconnect to use the change' } else { ' for the next connection' })."
    }
    try { Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) } catch {}     # The monitor reads Obscura again at once.
    Write-Host $text
    Write-Status 'obscura' @{text=$text; ok=$true; mode=$Name}
}

function Show-SettingsMenu {
    $blocks = [ordered]@{ad='Ads'; tracker='Trackers'; malware='Malware'; adult='Adult'; gambling='Gambling'; socialMedia='Social media'}
    # killSwitch is omitted: Obscura only implements it on Linux.
    $flags = [ordered]@{tcpTlsTunnel='TCP fallback instead of QUIC (for networks that block UDP)'; postQuantumTunnel='Post-quantum tunnel'
        quicFramePadding='QUIC frame padding'; forceSmallMtu='Small packet size (MTU)'}
    while ($true) {
        $status = Get-ObscuraStatus
        $current = $status.dnsContentBlock
        Write-Host "`nOBSCURA SETTINGS" -ForegroundColor Cyan
        Write-Host 'Content blocking (Mullvad DNS filters; no effect while custom DNS is set):'
        $i = 0
        $keys = @()
        foreach ($k in $blocks.Keys) { $i++; $keys += "b:$k"; Write-Host ("  [{0}] {1,-14} {2}" -f $i,$blocks[$k],$(if ($current.$k) { 'On' } else { 'Off' })) }
        Write-Host 'Experimental (Obscura feature flags, apply on the next connect):'
        foreach ($k in $flags.Keys) { $i++; $keys += "f:$k"; Write-Host ("  [{0}] {1,-58} {2}" -f $i,$flags[$k],$(if ($status.featureFlags.$k) { 'On' } else { 'Off' })) }
        Write-Host ("  [A] Connect when the official Obscura app opens     {0}" -f $(if ($status.autoConnect) { 'On' } else { 'Off' }))
        Write-Host '  [K] Rotate WireGuard key'
        Write-Host ("  [W] Rotate it by itself                            {0}" -f $(switch (Read-LocalText 'KeyChange') { 'daily' { 'Daily' } 'connect' { 'Every connection' } default { 'Every 30 days, by Obscura' } }))
        Write-Host ("  [L] Reach local networks behind your router        {0}" -f $(if (Get-LanAccess) { 'On' } else { 'Off' }))
        Write-Host '  [R] Reconnect now to apply changes'
        $c = Read-Choice '[Enter] Back'
        try {
            if ($c -eq '') { return }
            if ($c -match '^[0-9]+$' -and [int]$c -ge 1 -and [int]$c -le $keys.Count) {
                $kind,$name = $keys[[int]$c-1].Split(':')
                if ($kind -eq 'b') {
                    $value = [ordered]@{}
                    foreach ($k in $blocks.Keys) { $value[$k] = [bool]$current.$k }
                    $value[$name] = !$value[$name]
                    $null = Invoke-ObscuraService @{setDnsContentBlock=@{value=$value}}
                } else {
                    $null = Invoke-ObscuraService @{setFeatureFlag=@{flag=$name; active=![bool]$status.featureFlags.$name}}
                }
            } elseif ($c -eq 'A' -or $c -eq 'a') {
                $null = Invoke-ObscuraService @{setAutoConnect=@{enable=![bool]$status.autoConnect}}
            } elseif ($c -eq 'K' -or $c -eq 'k') {
                Reset-WireGuardKey
                Write-Host 'WireGuard key rotated. It is used from the next connect.' -ForegroundColor Green
            } elseif ($c -eq 'W' -or $c -eq 'w') {
                $pick = Read-Choice '[1] Daily   [2] Every connection   [3] Leave it to Obscura'
                if ($pick -in '1','2','3') { Save-LocalValue 'KeyChange' @{'1'='daily'; '2'='connect'; '3'=''}[$pick] }
            } elseif ($c -eq 'L' -or $c -eq 'l') {
                Invoke-ObscuraSetting 'lan' (!(Get-LanAccess))
            } elseif ($c -eq 'R' -or $c -eq 'r') { $null = Invoke-ObscuraReconnect }
        } catch { Write-Warning $_.Exception.Message }
    }
}

