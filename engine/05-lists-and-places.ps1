# Starts reading lists that are needed soon, all at the same time. Read-Json takes them from here.
function Start-ListDownload([string[]]$Urls) {
    $script:Downloads = @{}; $script:DownloadClock = [Diagnostics.Stopwatch]::StartNew()
    try {
        $null = [Reflection.Assembly]::Load('System.Net.Http, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a')
        $handler = [Net.Http.HttpClientHandler]::new()
        $handler.AutomaticDecompression = [Net.DecompressionMethods]'GZip,Deflate'
        $client = [Net.Http.HttpClient]::new($handler)
        $client.Timeout = [TimeSpan]::FromSeconds(35)
        foreach ($url in $Urls) { $script:Downloads[$url] = $client.GetByteArrayAsync($url) }
    } catch {}     # Read-Json then asks for them itself.
}

# A list this run read from the internet less than two minutes ago, or a new one. Never a saved copy.
function Read-RecentJson([string]$Url) {
    $had = if ($script:LiveLists) { $script:LiveLists[$Url] }
    if ($had -and $had.clock.Elapsed.TotalSeconds -lt 120) { return ($had.text | ConvertFrom-Json) }
    return Read-Json $Url
}

function Read-Json($Url) {
    $last = if ($HaveCatalogCopy) { 1 } else { 3 }
    $wait = if ($HaveCatalogCopy) { 12 } else { 35 }
    for ($attempt=1; $attempt -le $last; $attempt++) {
        try {
            $early = if ($script:Downloads) { $script:Downloads[[string]$Url] }
            if ($early) { $script:Downloads.Remove([string]$Url) }
            # One that nobody used for two minutes, such as while the menu waited for an answer, no longer counts as live.
            if ($early -and !($script:DownloadClock.Elapsed.TotalSeconds -ge 120)) {
                try { if (!$early.Wait($wait*1000)) { throw 'The operation has timed out.' } } catch { throw $_.Exception.GetBaseException() }
                $bytes = $early.Result
            } else { $bytes = (Invoke-WebRequest -UseBasicParsing -Uri $Url -TimeoutSec $wait).RawContentStream.ToArray() }
            $script:JsonText = [Text.Encoding]::UTF8.GetString($bytes)
            $list = $script:JsonText | ConvertFrom-Json
            if (([string]$Url).StartsWith("$ObscuraApi/")) {
                if (!$script:LiveLists) { $script:LiveLists = @{} }
                $script:LiveLists[[string]$Url] = @{text=$script:JsonText; clock=[Diagnostics.Stopwatch]::StartNew()}
            }
            return $list
        } catch {
            if ($attempt -eq $last) {
                $why = if ($Admin -and (Get-KillSwitch).on -and (Get-KillSwitchFilters) -gt 0) { ' The kill switch may be blocking it. Turn it off to connect this way.' }
                throw "Cannot read $Url - $($_.Exception.Message)$why"
            }
            Start-Sleep -Seconds $attempt
        }
    }
}

# Server lists used to find or name an exit. When the tunnel stops carrying traffic the lists cannot be read either,
# so a copy up to 7 days old makes it possible to leave that exit. The firewall and strict mode always read live lists.
function Read-Catalog([string]$Url,[string]$Name) {
    $file = if ($CatalogDir) { [IO.Path]::Combine($CatalogDir,"$Name.json") }
    $HaveCatalogCopy = $file -and [IO.File]::Exists($file) -and ([datetime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($file)).TotalDays -lt 7
    if (!($HaveCatalogCopy -and $script:CatalogOffline)) {
        $script:JsonText = $null
        try {
            $live = Read-Json $Url
            if ($file -and $script:JsonText) {
                try { $null = [IO.Directory]::CreateDirectory($CatalogDir); Write-WholeFile $file $script:JsonText } catch {}
            }
            return $live
        } catch { if (!$HaveCatalogCopy) { throw }; $script:CatalogOffline = $true }
        Write-Warning 'The server lists cannot be read now. Using the last saved copy.'
    }
    return ([IO.File]::ReadAllText($file) | ConvertFrom-Json)
}

# Who hosts an entry server. Obscura does not say, so this goes by the network that announces its address. Every one of these
# belonged to Datacamp Limited, which Mullvad calls DataPacket, when they were looked up in RIPEstat on 23 December 2026.
# Any other address is unknown, never "different".
$EntryHosts = [ordered]@{DataPacket=@('121.127.40.0/24','121.127.44.0/24','138.199.24.0/23','138.199.40.0/23','138.199.51.0/24','152.233.22.0/23'
    '152.233.58.0/24','152.233.78.0/24','156.146.53.0/24','169.150.246.0/24','185.156.47.0/24','185.229.190.0/23','195.181.166.0/24','195.181.170.0/24'
    '212.102.40.0/23','212.102.48.0/24','212.102.54.0/23','212.102.58.0/23','46.151.196.0/24','79.127.130.0/24','79.127.137.0/24','79.127.207.0/24'
    '79.127.209.0/24','79.127.216.0/24','79.127.221.0/24','79.127.223.0/24','79.127.224.0/24','79.127.229.0/24','79.127.246.0/24','79.127.249.0/24'
    '79.127.255.0/24','84.17.54.0/23','87.249.128.0/24','89.187.166.0/23','89.187.170.0/23','89.187.184.0/22','89.222.109.0/24','89.222.113.0/24'
    '95.173.193.0/24','95.173.207.0/24'); 'IT7 Networks'=@('212.50.232.0/22')}
function Get-EntryHost([string]$Address) {
    if (!(Test-PublicAddress $Address)) { return '' }
    $number = { param($Text) $b = [Net.IPAddress]::Parse($Text).GetAddressBytes(); [Array]::Reverse($b); [BitConverter]::ToUInt32($b,0) }
    $ip = & $number $Address
    foreach ($name in $EntryHosts.Keys) {
        foreach ($range in $EntryHosts[$name]) {
            $start,$bits = $range.Split('/')
            $from = & $number $start
            if ($ip -ge $from -and $ip -lt $from + [math]::Pow(2,32-[int]$bits)) { return $name }
        }
    }
    return ''
}

# The companies behind both hops, and whether Mullvad owns the exit and runs it from RAM only. From the lists saved last.
# Nothing is looked up. Empty is unknown.
function Get-HopHosts([string]$Relay,[string]$Server) {
    $hosts = @{entry=''; exit=''; owned=$null; ram=$null}
    if (!$CatalogDir -or $Relay -notmatch '\A[A-Za-z0-9-]{2,32}\z' -or $Server -notmatch '\A[a-z0-9-]{3,64}\z') { return $hosts }
    try {
        $row = [IO.File]::ReadAllText([IO.Path]::Combine($CatalogDir,'relays.json')) | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_.id -eq $Relay } | Select-Object -First 1
        $hosts.entry = Get-EntryHost ([string]$row.ip_v4)
    } catch {}
    # The list is long, so only this server's line is read.
    try {
        $all = [IO.File]::ReadAllText([IO.Path]::Combine($CatalogDir,'mullvad.json'))
        $line = [regex]::Match($all,"`"hostname`":`"$Server`"[^{}]*").Value
        $hosts.exit = [regex]::Match($line,'"provider":"([^"\\]{1,40})"').Groups[1].Value
        foreach ($pair in @('owned','owned'),@('ram','stboot')) {
            $found = [regex]::Match($line,"`"$($pair[1])`":(true|false)")
            if ($found.Success) { $hosts[$pair[0]] = $found.Groups[1].Value -eq 'true' }
        }
    } catch {}
    return $hosts
}

# Only send ICMP to literal public IPv4 addresses. Ignore private and special ranges.
function Test-PublicAddress([string]$Address) {
    $ip = $null
    if ($Address -notmatch '^([0-9]{1,3}\.){3}[0-9]{1,3}$' -or
        ![Net.IPAddress]::TryParse($Address,[ref]$ip) -or $ip.ToString() -ne $Address) { return $false }
    $a,$b,$c,$d = $ip.GetAddressBytes()
    return !($a -in 0,10,127 -or $a -ge 224 -or
        ($a -eq 100 -and $b -ge 64 -and $b -le 127) -or
        ($a -eq 169 -and $b -eq 254) -or ($a -eq 172 -and $b -ge 16 -and $b -le 31) -or
        ($a -eq 192 -and ($b -eq 168 -or ($b -eq 0 -and $c -in 0,2) -or ($b -eq 88 -and $c -eq 99))) -or
        ($a -eq 198 -and ($b -in 18,19 -or ($b -eq 51 -and $c -eq 100))) -or
        ($a -eq 203 -and $b -eq 0 -and $c -eq 113))
}

function Get-CountryRegion([string]$Name) {
    $Name = $Name.Trim()
    if ($Name -in 'UK','U.K.','Britain','Great Britain','England','Scotland','Wales','Northern Ireland') { $Name='GB' }
    if ($Name -in 'USA','United States of America') { $Name='US' }
    if ($Name -match '^[a-z]{2}$') {
        try { return [Globalization.RegionInfo]::new($Name.ToUpperInvariant()) } catch { return }
    }
    foreach ($culture in [Globalization.CultureInfo]::GetCultures('SpecificCultures')) {
        try { $region=[Globalization.RegionInfo]::new($culture.Name) } catch { continue }
        if ($region.TwoLetterISORegionName -match '^[A-Z]{2}$' -and
            $Name -in $region.EnglishName,$region.NativeName,$region.DisplayName,$region.ThreeLetterISORegionName) {
            return $region
        }
    }
}

# Country of your own internet connection, from Cloudflare's trace page. The request is bound to the physical
# adapter, so it reports your real location even while a VPN is connected. Returns nothing if that isn't possible:
# without a physical adapter the answer would be the VPN exit's country, which is wrong.
function Get-IpCountry {
    $physical = Get-PhysicalAdapter
    if (!$physical) { return }
    $trace = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $physical.IP --connect-timeout 4 --max-time 6 'https://1.1.1.1/cdn-cgi/trace'
    if ($LASTEXITCODE -ne 0) { return }
    $loc = (($trace | Where-Object { $_ -like 'loc=*' } | Select-Object -First 1) -replace '^loc=','').Trim()
    if ($loc -match '^[A-Z]{2}$' -and $loc -notin 'XX','T1') { return Get-CountryRegion $loc }
}

# Fallback: the country set in Windows (Settings > Time & language > Region), then the regional format.
function Get-WindowsCountry {
    $geo = Get-ItemPropertyValue -LiteralPath 'HKCU:\Control Panel\International\Geo' -Name Name -ErrorAction SilentlyContinue
    if ($geo -match '^[A-Z]{2}$') { $r = Get-CountryRegion $geo; if ($r) { return $r } }
    $culture = [Globalization.RegionInfo]::CurrentRegion.TwoLetterISORegionName
    if ($culture -match '^[A-Z]{2}$') { return Get-CountryRegion $culture }
}

function Get-Median($Values) {
    $sorted = @($Values | Sort-Object)
    $n = $sorted.Count
    return ($sorted[[int][math]::Floor(($n-1)/2)] + $sorted[[int][math]::Floor($n/2)]) / 2.0
}

function Get-DistanceKm($Lat1,$Lon1,$Lat2,$Lon2) {
    $rad = [math]::PI / 180
    $dLat = ($Lat2-$Lat1)*$rad
    $dLon = ($Lon2-$Lon1)*$rad
    $h = [math]::Pow([math]::Sin($dLat/2),2) + [math]::Cos($Lat1*$rad)*[math]::Cos($Lat2*$rad)*[math]::Pow([math]::Sin($dLon/2),2)
    # 1.0, not 1: an integer first argument makes PowerShell pick Math.Min(int,int) and truncate.
    return 2 * 6371 * [math]::Asin([math]::Min(1.0,[math]::Sqrt($h)))
}

function Get-CountryName($Code) {
    try { return [Globalization.RegionInfo]::new(([string]$Code).ToUpperInvariant()).EnglishName } catch { return ([string]$Code).ToUpperInvariant() }
}

function Read-Choice([string]$Prompt) { return ([string](Read-Host $Prompt)).Trim() }

# ICMP from a chosen source address. Windows sends a packet out of the adapter that owns its source
# address, so binding to the physical adapter measures your own line even while Obscura is connected.
# Made only when something is pinged: compiling it takes a moment.
function Initialize-Ping {
    if ('ObscuraIcmp' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
public static class ObscuraIcmp {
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
'@
}

# The adapter that carries the default route outside any VPN tunnel.
function Get-PhysicalAdapter {
    $vpn = 'Obscura|WireGuard|Wintun|Mullvad|Nym|TAP-|TUN|Tunnel'
    $best = $null
    foreach ($route in @(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue)) {
        $adapter = Get-NetAdapter -InterfaceIndex $route.ifIndex -ErrorAction SilentlyContinue
        if (!$adapter -or $adapter.Status -ne 'Up' -or "$($adapter.Name) $($adapter.InterfaceDescription)" -match $vpn) { continue }
        $metric = $route.RouteMetric + (Get-NetIPInterface -InterfaceIndex $route.ifIndex -AddressFamily IPv4).InterfaceMetric
        $ip = Get-NetIPAddress -InterfaceIndex $route.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
            Where-Object { $_.IPAddress -notlike '169.254.*' } | Select-Object -First 1
        if ($ip -and (!$best -or $metric -lt $best.Metric)) {
            $best = [pscustomobject]@{IP=$ip.IPAddress; Name=$adapter.Name; Index=$route.ifIndex; Metric=$metric; Hop=[string]$route.NextHop}
        }
    }
    return $best
}

