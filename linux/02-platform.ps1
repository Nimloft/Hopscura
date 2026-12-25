# ============================================================================================
# What Linux does differently. A function here replaces the one with the same name in engine/.
# ============================================================================================
# ---- Saved values: a file per value, in the folder that stands in for a registry key
function Get-ValueFile([string]$Key,[string]$Name) {
    if ($Name -notmatch '\A[A-Za-z0-9_-]{1,64}\z') { throw "Not a setting: '$Name'." }
    # Names do not depend on capitals on Windows, so they do not here either.
    $there = Get-ChildItem -LiteralPath $Key -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq "$Name.json" } | Select-Object -First 1
    if ($there) { return $there.FullName }
    return "$Key/$Name.json"
}
function Get-ItemProperty {
    [CmdletBinding()] param([string]$LiteralPath,[string]$Name)
    $files = if ($Name) { $file = Get-ValueFile $LiteralPath $Name; if ([IO.File]::Exists($file)) { Get-Item -LiteralPath $file } }
        else { Get-ChildItem -LiteralPath $LiteralPath -File -Filter *.json -ErrorAction SilentlyContinue }
    $values = [ordered]@{}
    foreach ($file in $files) { $values[$file.BaseName] = [IO.File]::ReadAllText($file.FullName) }
    if ($values.Count) { [pscustomobject]$values }
}
function Set-ItemProperty {
    [CmdletBinding()] param([string]$LiteralPath,[string]$Name,$Value)
    Write-WholeFile (Get-ValueFile $LiteralPath $Name) ([string]$Value)
}
function Remove-ItemProperty {
    [CmdletBinding()] param([string]$LiteralPath,[string[]]$Name)
    foreach ($one in $Name) { [IO.File]::Delete((Get-ValueFile $LiteralPath $one)) }
}
function Write-WholeFile([string]$Path,[string]$Text) {
    $new = "$Path.$PID.tmp"
    try { [IO.File]::WriteAllText($new,$Text); [IO.File]::Move($new,$Path,$true) } finally { [IO.File]::Delete($new) }
}

# ---- Obscura's service: a socket. It says hello first, then takes one command and closes after its reply.
function Open-ObscuraSocket([int]$TimeoutMs) {
    $refused = $false
    # The second socket is for a user who was added to the group since signing in.
    foreach ($path in '/run/obscura.sock','/run/obscura-live-groups.sock') {
        $socket = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix,[Net.Sockets.SocketType]::Stream,[Net.Sockets.ProtocolType]::Unspecified)
        $kept = $false
        try {
            if ($TimeoutMs) { $socket.ReceiveTimeout = $TimeoutMs; $socket.SendTimeout = $TimeoutMs }
            try { $socket.Connect([Net.Sockets.UnixDomainSocketEndPoint]::new($path)) }
            catch {
                if ($_.Exception.GetBaseException().SocketErrorCode -eq [Net.Sockets.SocketError]::AccessDenied) { $refused = $true; continue }
                if (!(Test-ObscuraInstalled)) { throw 'Obscura is not installed. Get it from obscura.net.' }
                throw "Obscura's service is not running. Start it with: sudo systemctl start obscura"
            }
            $stream = [Net.Sockets.NetworkStream]::new($socket,$true)
            $size = Read-MessageSize $stream 4096
            $hello = [Text.Encoding]::UTF8.GetString((Read-PipeBytes $stream $size)) | ConvertFrom-Json
            if ($hello.denied) { $refused = $true; continue }
            $kept = $true
            return $stream
        } finally { if (!$kept) { $socket.Dispose() } }
    }
    if ($refused) { throw 'Your user may not control Obscura yet. Run this once: sudo obscura add-operator $USER' }
}
function Read-MessageSize($Stream,[int]$Limit) {
    $head = Read-PipeBytes $Stream 4
    [Array]::Reverse($head)
    $size = [BitConverter]::ToUInt32($head,0)
    if ($size -gt $Limit) { throw "The reply of Obscura's service was too large." }
    return [int]$size
}
function Invoke-ObscuraService($Command,[int]$TimeoutMs = 0) {
    $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Command -Compress -Depth 12))
    $stream = Open-ObscuraSocket $TimeoutMs
    try {
        $length = [BitConverter]::GetBytes([uint32]$body.Length)
        [Array]::Reverse($length)
        $stream.Write($length,0,4)
        $stream.Write($body,0,$body.Length)
        $stream.Flush()
        $all = [IO.MemoryStream]::new()
        $part = [byte[]]::new(65536)
        while (($read = $stream.Read($part,0,$part.Length)) -gt 0) {
            $all.Write($part,0,$read)
            if ($all.Length -gt 10000000) { throw "The reply of Obscura's service was too large." }
        }
    } finally { $stream.Dispose() }
    if (!$all.Length) { throw "Obscura's service closed the connection." }
    $reply = [Text.Encoding]::UTF8.GetString($all.ToArray()) | ConvertFrom-Json
    $names = @($reply.PSObject.Properties.Name)
    if ($names -contains 'Err') { throw "Obscura's service returned an error: $($reply.Err)" }
    if ($names -notcontains 'Ok') { throw "Unexpected reply from Obscura's service. Obscura may have been updated." }
    return $reply.Ok
}
function Test-ObscuraInstalled { [IO.File]::Exists('/usr/bin/obscura') }
function Start-ObscuraService { $null = Get-ObscuraStatus }
function Test-Elevated { try { $null = Get-ObscuraStatus; $true } catch { $false } }
function Invoke-Disconnect { Set-ObscuraTunnel $null $false; Wait-ObscuraDisconnected }
# Obscura's kill switch ends with a disconnect, and programs then use the normal connection until the VPN is back. So the way to
# another entry server is through another exit in the same country.
function Get-Detour($Now) {
    if ($Now.State -eq 'disconnected' -or !$Now.Exit.id) { return '' }
    try { $all = @((Read-Catalog "$ObscuraApi/exits2" 'exits').exits | Where-Object { $_.id -cne $Now.Exit.id -and $_.country_code -eq $Now.Exit.country_code }) }
    catch [OperationCanceledException] { throw } catch { return '' }
    return [string](@($all | Where-Object { $_.city_code -eq $Now.Exit.city_code })+$all | Select-Object -First 1).id
}
function Close-OldRoute($Now,[string]$ExitId,[string]$Detour) {
    if ($Now.State -eq 'connected' -and $Now.Exit.id -cne $ExitId) { return }       # Going to another exit is a new connection already.
    if ($Detour) { Set-ObscuraTunnel @{exit=@{id=$Detour}} $true -RankedExit; $null = Wait-ObscuraConnected $Detour; return }
    Write-Warning 'The VPN has to disconnect for a moment, so programs can use your normal connection until it is back.'
    Set-ObscuraTunnel $null $false
    Wait-ObscuraDisconnected
}

# ---- The kill switch is Obscura's own. It is on from connecting until you disconnect, and cannot be turned off.
# Everything outside the VPN is blocked then, so exits cannot be pinged directly.
function Get-KillSwitch { @{on=$(try { (Get-ObscuraState).State -ne 'disconnected' } catch { $false }); lan=(Get-LanAccess)} }
function Get-KillSwitchFilters { 0 }
function Use-KillSwitch { '' }
function Clear-KillSwitchFilters {}
function Get-KillSwitchState([string]$VpnState) {
    if ($VpnState -eq 'connected') { return 'on' }
    if ($VpnState -eq 'connecting') { if (Test-JobRunning) { return 'on' }; return 'blocking' }
    return 'ready'
}
function Close-OutsideConnection {}
function Initialize-NextStep {}

# ---- Local networks: a setting of Obscura's
function Get-LanAccess { try { [bool](Get-ObscuraStatus).localNetworkAccess } catch { $true } }
function Sync-LanRoutes {}

# ---- DNS providers. dns-rules points Obscura's connection at the chosen one, and its service keeps it that way.
# Encrypted ones are reached through dns-relay.ps1, because systemd-resolved does not check who answers.
function Read-NamedLines([string]$Path) {
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($Path)) { $n,$v = $line.Split('=',2); $values[$n] = [string]$v }
    return $values
}
function Get-DnsPause {
    $until = 0L
    try { $null = [long]::TryParse([IO.File]::ReadAllText("$DnsRun/dns.pause").Trim(),[ref]$until) } catch [IO.IOException] {}
    if ($until*1000 -gt [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) { return $until*1000 }
    return 0L
}
# The choice in use, in the shape the shared code knows. temp: only a pause of Obscura's own content blocking.
function Get-DnsTaskConfig {
    try { $c = Read-NamedLines $DnsChoiceFile }
    catch [UnauthorizedAccessException] { throw 'Sign out and in again, so that Hopscura can read its DNS settings.' }
    catch [IO.IOException] { if (Get-DnsPause) { return [pscustomobject]@{ver=2; temp=$true} }; return }
    [pscustomobject]@{ver=2; provider=$c.provider; name=$c.name; label=$c.name; id=[string]$c.id; device=[string]$c.device; servers=@($c.servers.Split(' '))
        template=[string]$c.template; relay=[string]$c.relay; over=@(([string]$c.over).Split(',') | Where-Object { $_ }); nextdns=($c.provider -eq 'nextdns')}
}
# What the service reports, with the names the Windows task uses.
function Get-DnsServiceState {
    $c = try { Read-NamedLines "$DnsRun/dns.state" } catch { @{} }
    & systemctl is-active -q hopscura-dns.service
    [pscustomobject]@{DnsHealth=$c.health; DnsCheckedAt=([long]$c.checked*1000); DnsServers=$c.note; DnsPausedUntil=(Get-DnsPause); Running=($LASTEXITCODE -eq 0)}
}
# The servers in use, or nothing while Obscura is not connected or without systemd-resolved, which is only needed to choose
# another provider. Behind the relay: the ones it asks.
function Test-Resolved { [bool](Get-Command resolvectl -CommandType Application -ErrorAction SilentlyContinue) }
# Obscura leaves its adapter in place after disconnecting, but without DNS servers.
function Test-ObscuraDns { (Test-Path -LiteralPath $NrptKey) -and (Test-Resolved) -and [string](& resolvectl dns obscuravpn 2>$null) -match ':\s*\S' }
function Get-NrptServers {
    if (!(Test-Path -LiteralPath $NrptKey) -or !(Test-Resolved)) { return }
    $now = ([string](& resolvectl dns obscuravpn 2>$null) -replace '^[^:]*:\s*','').Trim() -replace '\s+',';'
    if ($now -eq $DnsRelayAddress) { $config = Get-DnsTaskConfig; if ($config.servers) { return @($config.servers) -join ';' } }
    return $now
}
function Get-DnsClientNrptPolicy { [CmdletBinding()] param() [pscustomobject]@{NameServers="$(Get-NrptServers)".Split(';')} }
# The relay has no unencrypted path.
function Test-DnsEncrypted([string]$Servers,[string]$Template) { return [bool]($Servers -and $Template) }
# Here the address only gives the name on the certificate: lookups use DNS over TLS. So a name alone will do.
function Test-CustomDns($Servers,[string]$Template) {
    $list = @($Servers | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    if (!$list.Count -or $list.Count -gt 4) { throw 'Enter one to four DNS server IP addresses.' }
    $clean = @(foreach ($s in $list) {
        $ip = $null
        if ($s -notmatch '\A([0-9]{1,3}(\.[0-9]{1,3}){3}|[0-9A-Fa-f:.]*:[0-9A-Fa-f:.]*)\z' -or ![Net.IPAddress]::TryParse($s,[ref]$ip)) { throw "Not a valid IP address: $s" }
        if ([Net.IPAddress]::IsLoopback($ip) -or (Test-LocalServers @($ip.ToString()))) { throw "Obscura blocks DNS servers on your own network: $s" }
        $ip.ToString()
    })
    $Template = $Template.Trim()
    if ($Template -match '\A(?=.{1,253}\z)[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)+\z') { $Template = "https://$Template/dns-query" }
    if ($Template -and $Template -notmatch '\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]*\z') { throw 'The DNS over TLS name must look like dns.example.com.' }
    [pscustomobject]@{servers=$clean; template=$Template}
}
function Test-LocalServers($Servers) {
    foreach ($s in $Servers) { if ([string]$s -match '\A(10\.|127\.|192\.168\.|169\.254\.|172\.(1[6-9]|2[0-9]|3[01])\.|f[cd][0-9a-f]{2}:|fe[89ab][0-9a-f]:|::1\z)') { return $true } }
    return $false
}
function Assert-DnsAllowed([string]$Provider,$Servers) {
    if ($Provider -eq 'network') { throw 'Obscura for Linux blocks DNS outside the VPN, so your network''s own DNS cannot be used.' }
}
# What dns-rules saves, one name=value per line.
function Get-DnsLines($Choice) {
    "provider=$($Choice.provider)"; "name=$($Choice.name)"; "id=$($Choice.id)"; "device=$($Choice.device)"; "servers=$(@($Choice.servers) -join ' ')"
    "template=$($Choice.template)"; "relay=$($Choice.relay)"; "over=$(@($Choice.over) -join ',')"
    if ($Choice.provider -eq 'nextdns') { 'nextdns=1' }
    if ($Choice.relay) {
        $relay = New-DnsRelayConfig $Choice
        "mode=$($relay.mode)"
        if ($relay.key) { "key=$($relay.key)" }
        foreach ($u in $relay.up) { "up=$($u.k)|$(@($u.a) -join ',')|$($u.t)|$($u.o)" }
        foreach ($r in $relay.relays) { "via=$r" }
    } elseif ($Choice.tls) {
        'mode=single'
        # The device is part of the name with these two.
        $name = $(if ($Choice.device) { "$($Choice.device)-" }) + $Choice.tls
        "up=$($Choice.provider)|$(@($Choice.servers) -join ',')|$name|"
    }
}
function Invoke-DnsTool([string[]]$Arguments,[string[]]$Lines) { Invoke-RootTool $DnsTool $Arguments $Lines; return ($LASTEXITCODE -eq 0) }
function Remove-CustomDns {
    if (!(Get-DnsTaskConfig)) { return }                # Nothing to undo, so no password.
    if (!(Invoke-DnsTool 'clear')) { throw 'That needs your password.' }
}
# -NoWait: do not wait until the provider has answered.
function Set-Dns($Choice,[switch]$NoWait) {
    if ($Choice.provider -eq 'obscura') {
        $problem = Reset-Dns
        if ($problem) { throw "Obscura's own DNS could not be put back. Try again. $problem" }
        Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green
        return
    }
    Assert-DnsAllowed $Choice.provider $Choice.servers
    if (!(Invoke-DnsTool 'set' @(Get-DnsLines $Choice))) { throw 'DNS was not changed. That needs your password.' }
    if (!$NoWait -and (Test-ObscuraDns)) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $encrypted = $Choice.relay -or $Choice.tls
        while ($encrypted -and [string](& resolvectl dns obscuravpn 2>$null) -notlike "*: $DnsRelayAddress*") {
            if ($clock.Elapsed.TotalSeconds -gt 30) {
                $problem = Reset-Dns
                throw "Hopscura's DNS service did not start$(if ($problem) { '. Choose Obscura DNS to go back' } else { ', so Obscura''s own DNS is back in use' }). To see why: journalctl -u hopscura-dns-relay"
            }
            Start-Sleep -Milliseconds 300
        }
    }
    Write-Host "DNS set: $($Choice.name)" -ForegroundColor Green
    Write-Host 'It is applied again whenever Obscura connects.'
}
function Suspend-DnsFilter([int]$Minutes = 5) {
    if ($Minutes -lt 1 -or $Minutes -gt 60) { throw 'Pause for 1 to 60 minutes.' }
    if (!(Test-ObscuraDns)) { throw 'Connect Obscura first.' }
    if (!(Get-DnsTaskConfig) -and (Get-NrptServers) -notmatch '^100\.64\.0\.') { throw 'There is no DNS filter to pause.' }
    if (!(Invoke-DnsTool @('pause',"$Minutes"))) { throw 'The DNS filter was not paused.' }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-NrptServers) -ne $TunnelDns) {
        if ($clock.Elapsed.TotalSeconds -gt 15) { throw 'The DNS filter was not paused. Try again.' }
        Start-Sleep -Milliseconds 300
    }
    Write-Host "DNS filter paused for $Minutes min. Lookups use Mullvad DNS inside the VPN." -ForegroundColor Yellow
}
function Resume-DnsFilter {
    if (!(Get-DnsPause)) { return }
    if (!(Invoke-DnsTool 'resume')) { throw 'The DNS filter is still paused. Try again.' }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-ObscuraDns) -and (Get-NrptServers) -eq $TunnelDns -and $clock.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 400 }
    if ((Get-NrptServers) -eq $TunnelDns) { throw 'The DNS filter did not come back. Lookups still use Mullvad DNS inside the VPN. Choose your DNS provider again.' }
    Write-Host 'DNS filter is back on.' -ForegroundColor Green
}
function Test-DnsWorks {
    foreach ($i in 1..6) {
        $null = & timeout 6 resolvectl query --cache=no --legend=no -4 example.com 2>$null
        if ($LASTEXITCODE -eq 0) { return $true }
        Start-Sleep -Milliseconds 700
    }
    return $false
}
function Get-SavedNextDns {
    $item = Get-ItemProperty -LiteralPath $SettingsKey
    if ($item -and ([string]$item.NextDnsProfile).Trim('"') -match '\A[0-9a-z]{6}\z') { [pscustomobject]@{Profile=([string]$item.NextDnsProfile).Trim('"'); Device=([string]$item.NextDnsDevice).Trim('"')} }
}
function Resolve-DnsName {
    [CmdletBinding()] param([string]$Name,[string]$Type,[switch]$QuickTimeout)
    [Net.Dns]::GetHostAddresses($Name)
}

# ---- Places and the network
# Older names of time zones, which zone.tab leaves out. The links in tzdata do not help: Iceland's leads to Ivory Coast.
# Home in linux/app/Adapter.cs has the same list.
$OldZones = 'AR America/Buenos_Aires America/Catamarca America/Cordoba America/Jujuy America/Mendoza America/Rosario America/Argentina/ComodRivadavia;AS Pacific/Samoa US/Samoa;AU Australia/*;BD Asia/Dacca;BR America/Porto_Acre Brazil/*;BT Asia/Thimbu;CA America/Coral_Harbour America/Montreal America/Nipigon America/Pangnirtung America/Rainy_River America/Thunder_Bay America/Yellowknife Canada/*;CL Chile/*;CN PRC Asia/Chongqing Asia/Chungking Asia/Harbin Asia/Kashgar;CU Cuba;EG Egypt;ER Africa/Asmera;FM Pacific/Ponape Pacific/Truk Pacific/Yap;FO Atlantic/Faeroe;GB GB GB-Eire Europe/Belfast;GL America/Godthab;HK Hongkong;ID Asia/Ujung_Pandang;IE Eire;IL Israel Asia/Tel_Aviv;IN Asia/Calcutta;IR Iran;IS Iceland;JM Jamaica;JP Japan;KI Pacific/Enderbury;KR ROK;LY Libya;MD Europe/Tiraspol;MH Kwajalein;ML Africa/Timbuktu;MM Asia/Rangoon;MN Asia/Choibalsan Asia/Ulan_Bator;MO Asia/Macao;MX America/Ensenada America/Santa_Isabel Mexico/*;NO Atlantic/Jan_Mayen;NP Asia/Katmandu;NZ NZ NZ-CHAT;PL Poland;PT Portugal;SG Singapore;TM Asia/Ashkhabad;TR Turkey Asia/Istanbul;TW ROC;UA Europe/Kiev Europe/Uzhgorod Europe/Zaporozhye;US Navajo America/Atka America/Fort_Wayne America/Indianapolis America/Knox_IN America/Louisville America/Shiprock US/*;VI America/Virgin;VN Asia/Saigon'
function Get-ZoneCountry([string]$Zone,[string]$File = '/usr/share/zoneinfo/zone.tab') {
    if ([IO.File]::Exists($File)) {
        foreach ($line in [IO.File]::ReadAllLines($File)) {
            $part = $line.Split("`t")
            if ($part.Count -ge 3 -and $part[2] -ceq $Zone -and $part[0] -match '\A[A-Z]{2}\z') { return $part[0] }
        }
    }
    foreach ($row in $OldZones.Split(';')) {
        $code,$names = $row.Split(' ')
        if ($Zone -cin $names -or ($Zone.Contains('/') -and "$($Zone.Split('/')[0])/*" -cin $names)) { return $code }
    }
}
# The country of the time zone. The language says less: many people use American English. So it is a guess, for a time zone
# without a country, such as UTC.
function Get-WindowsCountry {
    $script:HomeGuessed = $false
    $code = Get-ZoneCountry ([TimeZoneInfo]::Local.Id)
    if ($code) { return Get-CountryRegion $code }
    $script:HomeGuessed = $true
    $code = try { [Globalization.RegionInfo]::CurrentRegion.TwoLetterISORegionName } catch { '' }
    if ($code -match '\A[A-Z]{2}\z') { return Get-CountryRegion $code }
}
# Only without the VPN: with it, the answer would be the exit's country.
function Get-IpCountry {
    if ((Get-KillSwitch).on) { return }
    $trace = & curl -q -4 --silent --fail --noproxy '*' --connect-timeout 4 --max-time 6 'https://1.1.1.1/cdn-cgi/trace'
    if ($LASTEXITCODE -ne 0) { return }
    $loc = (($trace | Where-Object { $_ -like 'loc=*' } | Select-Object -First 1) -replace '^loc=','').Trim()
    if ($loc -match '^[A-Z]{2}$' -and $loc -notin 'XX','T1') { return Get-CountryRegion $loc }
}
function Get-PhysicalAdapter {
    $route = (& ip -j -4 route show default | ConvertFrom-Json) | Where-Object { $_.dev -and $_.dev -notmatch 'obscura|^wg|^tun|tailscale' } |
        Sort-Object { [int]$_.metric } | Select-Object -First 1
    if (!$route) { return }
    $ip = Get-InterfaceAddress $route.dev
    if ($ip) { return [pscustomobject]@{IP=$ip; Name=[string]$route.dev; Hop=[string]$route.gateway} }
}
function Get-InterfaceAddress([string]$Name) {
    $list = & ip -j -4 addr show dev $Name 2>$null | ConvertFrom-Json
    return [string](@($list | ForEach-Object { $_.addr_info } | Where-Object { $_.family -eq 'inet' -and $_.local }) | Select-Object -First 1).local
}
function Get-TunnelSource {
    $ip = Get-InterfaceAddress 'obscuravpn'
    if (!$ip) { throw "Obscura's tunnel is not up." }
    return $ip
}
function Get-NetworkName {
    $adapter = Get-PhysicalAdapter
    if (!$adapter) { return }
    $name = try { & nmcli -e no -g GENERAL.CONNECTION device show $adapter.Name 2>$null | Select-Object -First 1 } catch {}
    return [string]$name
}
function Get-TunnelCounters {
    $nic = [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.Name -eq 'obscuravpn' } | Select-Object -First 1
    if ($nic) { $nic.GetIPStatistics() }
}
function Get-Service {
    [CmdletBinding()] param([string]$Name)
    if (!(Test-ObscuraInstalled)) { return }
    $is = & systemctl is-active obscura.service 2>$null
    [pscustomobject]@{StartType=''; Status=$(if ($is -eq 'activating') { 'StartPending' } elseif ($is -eq 'active') { 'Running' } else { 'Stopped' })}
}
# The first program from the list that is open. Windows' names end in .exe, and so do Windows games here.
function Get-AppRule($Rules,$Running) {
    foreach ($rule in $Rules) {
        if ([string]$rule.app -match '\A[^\\/:*?"<>|]{1,100}\z' -and [string]$rule.profile -match $ProfilePattern -and [string]$rule.app -in $Running) { return $rule }
    }
}
# See the shared Wait-StatusChange.
function Open-StatusWatch([string]$Version) {
    $pipe = Open-ObscuraSocket 1000
    try {
        $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json @{getStatus=@{knownVersion=$Version}} -Compress))
        $length = [BitConverter]::GetBytes([uint32]$body.Length)
        [Array]::Reverse($length)
        $pipe.Write($length,0,4); $pipe.Write($body,0,$body.Length); $pipe.Flush()
        return @{pipe=$pipe; version=$Version; clock=[Diagnostics.Stopwatch]::StartNew(); read=$pipe.ReadAsync([byte[]]::new(4),0,4)}
    } catch { $pipe.Dispose(); throw }
}
# Queue a job, as the app does. False when another one is running.
function Send-Request([hashtable]$Job) {
    if (Test-JobRunning -Now) { return $false }
    $path = "$StateKey/request.json"
    $Job.origin = 'network'
    # A request nobody picked up would block every later one.
    if ([IO.File]::Exists($path) -and [math]::Abs(([datetime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($path)).TotalSeconds) -gt 20) { [IO.File]::Delete($path) }
    try { $stream = [IO.File]::Open($path,'CreateNew','Write','None') } catch { return $false }
    try { $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Job -Compress)); $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    & setsid -f "$PSScriptRoot/desktop/hopscura-engine" -NoProfile -NonInteractive -File "$PSScriptRoot/run.ps1" *> $null
    return $true
}
# The name and the shape the shared ranking uses.
function Initialize-Ping {}
class ObscuraIcmp {
    static [int[]] Ping([string]$Source,[string[]]$Targets,[int]$TimeoutMs,[int]$Parallel) {
        $result = [int[]]::new($Targets.Length)
        [Array]::Fill($result,-1)
        # The next one starts as soon as any has finished, so a slow server does not hold up a whole group.
        $busy = [Collections.Generic.List[Threading.Tasks.Task]]::new()
        $about = @{}
        $next = 0
        while ($next -lt $Targets.Length -or $busy.Count) {
            while ($next -lt $Targets.Length -and $busy.Count -lt $Parallel) {
                $ping = [Net.NetworkInformation.Ping]::new()
                $task = $ping.SendPingAsync($Targets[$next],$TimeoutMs)
                $busy.Add($task); $about[$task.Id] = @{at=$next; ping=$ping}
                $next++
            }
            $at = [Threading.Tasks.Task]::WaitAny($busy.ToArray())
            $task = $busy[$at]; $busy.RemoveAt($at)
            $one = $about[$task.Id]; $about.Remove($task.Id)
            try { if ("$($task.Result.Status)" -eq 'Success') { $result[$one.at] = [int]$task.Result.RoundtripTime } } catch {}
            $one.ping.Dispose()
        }
        return $result
    }
}

# ---- Entry server rules: a firewall table of our own, next to Obscura's. entry-rules and dns-rules are the only tools that run as root.
function Get-SavedBlocks { if ([IO.File]::Exists($SavedRules)) { @([IO.File]::ReadAllLines($SavedRules) | Where-Object { Test-PublicAddress $_ }) } else { @() } }
# In a terminal sudo asks for the password. The app has no terminal, so there the desktop asks, unless sudo needs none.
function Invoke-RootTool([string]$Tool,[string[]]$Arguments,[string[]]$Lines) {
    $how = 'sudo'
    if ($StatusFile) { & sudo -n true *> $null; if ($LASTEXITCODE -ne 0) { $how = 'pkexec' } }
    if ($Lines.Count) { $Lines | & $how $Tool @Arguments | Out-Host } else { & $how $Tool @Arguments | Out-Host }
}
function Invoke-RulesTool([string]$Mode,[string[]]$Addresses) { Invoke-RootTool $RulesTool $Mode $Addresses }
function Set-RelayRule([string[]]$Addresses) {
    if (!$Addresses.Count -and !(Get-SavedBlocks).Count) { return }     # Nothing to change, so no password.
    if ($Addresses.Count) { Invoke-RulesTool 'set' $Addresses } else { Invoke-RulesTool 'clear' }
    if ($LASTEXITCODE -ne 0) { throw 'The entry server rules were not changed. They need your password, and nftables.' }
}
function Set-RelayPolicy($Policy,$List,$Known) {
    $blocks = @()
    if ($null -ne $Known) { $blocks = @($Known) }
    elseif ($Policy.only -or $Policy.exclude -or $Policy.relay -or $Policy.skip) {
        if (!$List) { $List = @(Read-RecentJson "$ObscuraApi/relays") }
        $blocks = @(Get-RelayBlocks $Policy $List)
        Test-Cancel
    }
    $prior = @(Get-SavedBlocks)
    if (!$script:RulesBefore) { $script:RulesBefore = @{policy=(Read-RoutePolicy); blocks=$prior} }
    Set-RelayRule $blocks
    try { Set-ItemProperty -LiteralPath $StateKey -Name RelayPolicy -Value (ConvertTo-Json $Policy -Compress) }
    catch { try { Set-RelayRule $prior } catch { Write-Warning "The earlier rules could not be put back: $_" }; throw }
    if ($blocks.Count -or $prior.Count) { Write-Host "Firewall: $($blocks.Count) blocked entry servers. Stays until changed or cleared." }
}
function Get-FirewallReport {
    $rules = Read-RoutePolicy
    $saved = @(Get-SavedBlocks)
    # Without a saved list there is nothing to look for, so no password.
    if ($saved.Count) { Invoke-RulesTool 'check' }
    $on = $saved.Count -gt 0 -and $LASTEXITCODE -eq 0
    Write-Host "Entry server block active: $on. $($saved.Count) addresses."
    $blocked = @(@(Read-Json "$ObscuraApi/relays") | Where-Object { $_.ip_v4 -in $saved -or !(Test-Relay $rules $_) } |
        ForEach-Object { [pscustomobject]@{id=$_.id; city=$_.city_name; country=$_.country_code; ip=$_.ip_v4; listed=($on -and $_.ip_v4 -in $saved)} })
    Save-LocalValue 'FirewallReport' (ConvertTo-Json @{blocked=$blocked; addresses=$(if ($on) { $saved } else { @() }); enabled=$on; time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()} -Depth 5 -Compress)
    $blocked | Format-Table -AutoSize | Out-Host
}

# ---- Watching the connection in a terminal. The app uses the shared Invoke-Monitor.
function Watch-Connection {
    $interval = 20
    $samples = [Collections.Generic.List[object]]::new()
    $route = ''; $lastLine = ''; $lastSample = [datetime]::MinValue; $ms = $null
    Write-Host "Watching Obscura. Latency through the tunnel every $interval s. Ctrl+C to stop." -ForegroundColor Cyan
    while ($true) {
        $s = $null
        try { $s = Get-ObscuraState; $line = Format-ObscuraState $s } catch { $line = $_.Exception.Message }
        $health = $null
        if ($s -and $s.State -eq 'connected') {
            $rules = Read-RoutePolicy
            $wrong = Get-CountryViolation $s $rules
            if ($rules.strict -and $wrong) {
                Set-ObscuraTunnel $null $false
                Write-Warning "Strict mode disconnected the VPN: $wrong. Traffic now goes outside it."
                Start-Sleep -Seconds 1
                continue
            }
            $now = "$($s.Relay.id)>$($s.Exit.id)"
            if ($now -ne $route) { $route = $now; $samples.Clear(); $lastSample = [datetime]::MinValue }
            if (((Get-Date)-$lastSample).TotalSeconds -ge $interval) {
                $lastSample = Get-Date
                $ms = $null
                try { $t = Read-TunnelSample (Get-TunnelSource); if ($t) { $ms = [int][math]::Round($t.Ms) } } catch {}
                Add-HealthSample $samples $ms
                Add-RouteSample (New-RouteSample $s (,$ms))
            }
            $limits = Read-SlowLimits
            $health = Get-HealthReport $samples $limits.percent $limits.extra
            $line += "  |  $(Get-LiveRoute $s)  |  $(if ($null -ne $ms) { "$ms ms" } else { '- ms' })  |  $(Format-Health $health)"
        } else { $route = '' }
        if ($line -ne $lastLine) {
            Write-Host "$(Get-Date -Format 'HH:mm:ss')  $line" -ForegroundColor $(if ($health.health -eq 'slow') { 'Yellow' } else { 'Gray' })
            $lastLine = $line
        }
        Start-Sleep -Seconds 1
    }
}

