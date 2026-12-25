# ============================================================================================
# Custom DNS
# Obscura's service forces every lookup to its DNS with a Windows NRPT rule and rewrites it on each
# (re)connect. Custom DNS replaces the rule's servers, and a SYSTEM task re-applies them after reconnects.
# Encrypted DNS goes through dnsproxy, which can use QUIC and HTTP/3. The task runs it and lets it out through the VPN only.
# Windows' own DNS over HTTPS takes over whenever dnsproxy cannot do its work, with fallback to plain DNS turned off.
# ============================================================================================
$DnsRelayFile = Join-Path $env:ProgramData 'Hopscura\DnsRelay.cs'   # Installed with the helper, where only administrators can change it
$DnsProxyCode = Join-Path $env:ProgramData 'Hopscura\DnsProxy.cs'
$DnsProxyProgram = Join-Path $env:ProgramData 'Hopscura\dnsproxy-0.87.1.exe'   # setup.ps1 installs this version and checks it
$DnsRelayAddress = '127.0.0.54'
$TunnelDns = '10.64.0.1'                      # Mullvad's own DNS inside the tunnel, without filters

# The ids are shared with the app (gui/Dns.cs) and the Stream Deck settings page. tests/dns.ps1 compares them.
# Control D serves every free filter from the same two addresses. Its per-filter addresses do not all answer over HTTPS.
function Get-DnsCatalog {
    $list = [ordered]@{}
    $rows = @(
        @('cloudflare','Cloudflare, unfiltered','1.1.1.1 1.0.0.1','cloudflare-dns.com'),
        @('cloudflare-security','Cloudflare, blocks malware','1.1.1.2 1.0.0.2','security.cloudflare-dns.com'),
        @('cloudflare-family','Cloudflare, family filter','1.1.1.3 1.0.0.3','family.cloudflare-dns.com'),
        @('controld-p0','unfiltered'), @('controld-p1','blocks malware'), @('controld-p2','blocks ads and trackers'), @('controld-family','family filter'),
        @('nextdns-free','NextDNS Free, unfiltered','45.90.28.0 45.90.30.0','dns.nextdns.io'),
        @('dnssb','DNS.SB, unfiltered','185.222.222.222 45.11.45.11','dot.sb','https://doh.dns.sb/dns-query'),
        @('adguard-unfiltered','AdGuard DNS, unfiltered','94.140.14.140 94.140.14.141','unfiltered.adguard-dns.com'),
        @('adguard','AdGuard DNS, blocks ads and trackers','94.140.14.14 94.140.15.15','dns.adguard-dns.com'),
        @('adguard-family','AdGuard DNS, family filter','94.140.14.15 94.140.15.16','family.adguard-dns.com'),
        @('quad9','Quad9, blocks malware','9.9.9.9 149.112.112.112','dns.quad9.net'),
        # Offered by 1.1.0. No longer listed, but profiles, schedules and keys that use them keep working.
        @('controld-p3','blocks ads and social media','old'), @('controld-oisd-basic','OISD Basic','old'), @('controld-oisd','OISD Full','old'),
        @('controld-hagezi-light','Hagezi Light','old'), @('controld-hagezi-normal','Hagezi Normal','old'), @('controld-hagezi-pro','Hagezi Pro','old'),
        @('controld-hagezi-proplus','Hagezi Pro Plus','old'), @('controld-hagezi-ultimate','Hagezi Ultimate','old'), @('controld-hagezi-tif','Hagezi Threat Intelligence','old'),
        @('dns4eu','DNS4EU, blocks malware','86.54.11.1 86.54.11.201','protective.joindns4.eu','old'),
        @('dns4eu-noads','DNS4EU, blocks malware and ads','86.54.11.13 86.54.11.213','noads.joindns4.eu','old'),
        @('dns4eu-child','DNS4EU, child protection filter','86.54.11.12 86.54.11.212','child.joindns4.eu','old'),
        @('dns4eu-unfiltered','DNS4EU, unfiltered','86.54.11.100 86.54.11.200','unfiltered.joindns4.eu','old')
    )
    foreach ($m in $rows) {
        $old = $m[-1] -eq 'old'
        if ($m[0] -like 'controld-*') {
            $k = $m[0] -replace '^controld-(?=oisd|hagezi)','x-' -replace '^controld-',''
            $list[$m[0]] = @{name="Control D Free, $($m[1])"; servers=@('76.76.2.11','76.76.10.11'); template="https://freedns.controld.com/$k"; tls="$k.freedns.controld.com"; old=$old}
        } else {
            $list[$m[0]] = @{name=$m[1]; servers=@($m[2].Split(' ')); tls=$m[3]; old=$old
                template=$(if ($m.Count -gt 4 -and !$old) { $m[4] } else { "https://$($m[3])/dns-query" })}
        }
    }
    return $list
}
function Get-ListedDns { $all = Get-DnsCatalog; @($all.Keys | Where-Object { !$all[$_].old }) }

# Oblivious DNS: a relay passes on a sealed lookup, so the resolver never learns who asked. Different people run the two.
function Get-ObliviousDns {
    @{relays=@('https://odoh-relay.numa.rs/relay|178.104.229.30','https://odoh-relay.sh2o.link/proxy|161.22.44.208')
        targets=@(@{k='Amsterdam'; a=@('198.140.141.46'); o='https://ams01.dnscry.pt/dns-query'}, @{k='Frankfurt'; a=@('45.82.120.61'); o='https://fra01.dnscry.pt/dns-query'},
            @{k='Dusseldorf'; a=@('5.175.180.171'); o='https://dus01.dnscry.pt/dns-query'})}
}

# The providers to spread over: from the request, else the ones saved for this Windows user, else a few independent ones.
function Get-SpreadIds($Spec) {
    $listed = Get-ListedDns
    $text = [string]$Spec.providers
    if (!$text) {
        # A saved list can name a provider that is no longer offered.
        $text = @(([string](Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue).DnsSpread).Split(',') | Where-Object { $_ -in $listed }) -join ','
        if ($text -notlike '*,*') { $text = 'dnssb,cloudflare,controld-p0,adguard-unfiltered' }
    }
    $ids = @($text.Split(',') | Select-Object -Unique)
    if ($ids.Count -lt 2 -or $ids.Count -gt 8) { throw 'Choose 2 to 8 DNS providers to spread lookups over.' }
    foreach ($id in $ids) { if ($id -notin $listed) { throw 'Unknown DNS provider.' } }
    return $ids
}

# The user's own endpoint at NextDNS or Control D, remembered per Windows user in the registry, never in this file.
function Get-SavedDnsId([string]$Provider) {
    if ($Provider -eq 'nextdns') { return Get-SavedNextDns }
    $item = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    if ($item.ControlDResolver -match '\A[a-z0-9]{4,32}\z') { [pscustomobject]@{Profile=[string]$item.ControlDResolver; Device=[string]$item.ControlDDevice} }
}

function Get-ApprovedDns {
    $raw = (Get-ItemProperty -LiteralPath $StateKey -Name DnsCustom -ErrorAction SilentlyContinue).DnsCustom
    if ($raw) { try { $raw | ConvertFrom-Json } catch {} }
}

function Test-CustomDns($Servers,[string]$Template) {
    $list = @($Servers | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    if (!$list.Count -or $list.Count -gt 4) { throw 'Enter one to four DNS server IP addresses.' }
    $clean = @(foreach ($s in $list) {
        $ip = $null
        if ($s -notmatch '\A([0-9]{1,3}(\.[0-9]{1,3}){3}|[0-9A-Fa-f:.]*:[0-9A-Fa-f:.]*)\z' -or ![Net.IPAddress]::TryParse($s,[ref]$ip)) { throw "Not a valid IP address: $s" }
        $ip.ToString()
    })
    if ($Template -and $Template -notmatch '\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]*\z') {
        throw 'The DNS over HTTPS address must start with https:// and include a path, e.g. https://host/dns-query'
    }
    [pscustomobject]@{servers=$clean; template=$Template}
}

# Turns a choice {provider,id,device} into the servers and template to use. Everything is checked here, because the
# request comes from a program without Administrator rights. Custom servers are only ever read from the copy an
# administrator approved, so a request can name them but not change them.
function Resolve-DnsChoice($Spec) {
    $provider = [string]$Spec.provider
    $id = ([string]$Spec.id).Trim().ToLowerInvariant()
    $device = ([string]$Spec.device -replace '[^A-Za-z0-9 \-]','').Trim()
    if ($device.Length -gt 40) { $device = $device.Substring(0,40).Trim() }
    $choice = @{provider=$provider; id=''; device=''; servers=@(); template=''; tls=''; name=''; relay=''; over=@()}
    switch ($provider) {
        'obscura' { $choice.name = 'Obscura DNS' }
        { $_ -in 'nextdns','controld' } {
            if (!$id) {
                $saved = Get-SavedDnsId $provider
                if (!$saved) { throw "Add your $(if ($provider -eq 'nextdns') { 'NextDNS profile' } else { 'Control D resolver' }) ID under Protection > DNS first." }
                $id = $saved.Profile
                if (!$Spec.device) { $device = $saved.Device }
            }
            $choice.id = $id
            if ($provider -eq 'nextdns') {
                if ($id -notmatch '\A[0-9a-z]{6}\z') { throw 'A NextDNS profile ID has 6 characters, from my.nextdns.io > Setup.' }
                $choice.device = $device -replace ' ','--'
                $choice.name = 'NextDNS'; $choice.servers = @('45.90.28.0','45.90.30.0'); $choice.tls = "$id.dns.nextdns.io"
                $choice.template = "https://dns.nextdns.io/$id"
            } else {
                if ($id -notmatch '\A[a-z0-9]{4,32}\z') { throw 'A Control D resolver ID has only letters and digits, from the endpoint in your Control D dashboard.' }
                $choice.device = $device -replace ' ','-'
                $choice.name = 'Control D'; $choice.servers = @('76.76.2.22','76.76.10.22'); $choice.tls = "$id.dns.controld.com"
                $choice.template = "https://dns.controld.com/$id"
            }
            if ($choice.device) { $choice.template += "/$($choice.device)" }
        }
        'custom' {
            $saved = Get-ApprovedDns
            if (!$saved) { throw 'Set up your custom DNS servers under Protection > DNS first.' }
            $checked = Test-CustomDns $saved.servers ([string]$saved.template)
            $choice.name = 'Custom DNS'; $choice.servers = @($checked.servers); $choice.template = $checked.template
            if ($checked.template) { $choice.tls = ([uri]($checked.template -replace '\{.*$','')).Host }
        }
        'spread' {
            $choice.over = @(Get-SpreadIds $Spec); $choice.relay = 'spread'
            $choice.name = "Spread over $($choice.over.Count) providers"; $choice.servers = @($DnsRelayAddress)
        }
        'oblivious' { $choice.relay = 'oblivious'; $choice.name = 'Oblivious DNS'; $choice.servers = @($DnsRelayAddress) }
        'network' {
            $physical = Get-PhysicalAdapter
            $lan = if ($physical) { @((Get-DnsClientServerAddress -InterfaceIndex $physical.Index -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses | Where-Object { $_ }) } else { @() }
            if (!$lan.Count) { throw 'No DNS server found on your network adapter.' }
            $choice.name = 'Your network''s DNS'; $choice.servers = $lan
        }
        default {
            $preset = if ($provider) { (Get-DnsCatalog)[$provider] }
            if (!$preset) { throw 'Unknown DNS provider.' }
            $choice.name = $preset.name; $choice.servers = @($preset.servers); $choice.template = $preset.template; $choice.tls = $preset.tls
        }
    }
    return $choice
}

function Get-DnsTaskConfig {
    $task = Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
    if ($task -and $task.Description) { try { return ($task.Description | ConvertFrom-Json) } catch {} }
}

function Get-NrptServers {
    if (Test-Path -LiteralPath $NrptKey) { return [string](Get-ItemProperty -LiteralPath $NrptKey).GenericDNSServers }
}

function Get-ObscuraAdapterDns {
    $adapter = Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceDescription -like 'Obscura*' -or $_.Name -like 'Obscura*' } | Select-Object -First 1
    if ($adapter) { @((Get-DnsClientServerAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses) }
}

# True while dnsproxy answers Windows' lookups.
function Test-DnsProxied($Config,[string]$Servers) { return [bool]($Config.proxy -and $Servers -eq $DnsRelayAddress) }

function Set-DnsState([string]$Name,$Value) {
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name $Name -Value ([string]$Value)
}

# True when Windows will use DNS over HTTPS for every one of these servers and never fall back to plain DNS.
function Test-DnsEncrypted([string]$Servers,[string]$Template) {
    if (!$Servers -or !$Template) { return $false }
    foreach ($ip in $Servers.Split(';')) {
        $doh = Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue
        if (!$doh -or $doh.DohTemplate -ne $Template -or !$doh.AutoUpgrade -or $doh.AllowFallbackToUdp) { return $false }
    }
    return $true
}

# What the app, the keys and the terminal show.
#   health  ok, checking, failing, paused, applying, stopped, waiting (Obscura is disconnected)
function Get-DnsInfo {
    $config = Get-DnsTaskConfig
    $now = Get-NrptServers
    $saved = Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue
    $time = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $until = 0L
    $null = [long]::TryParse([string]$saved.DnsPausedUntil,[ref]$until)
    $info = @{provider='obscura'; name='Obscura DNS'; id=''; device=''; encrypted=$false; servers=[string]$now; note=''; pausedUntil=0; health='ok'; relay=''; over=''; via=''}
    if ($null -eq $now) { $info.health = 'waiting' }
    if ($config -and !$config.temp) {
        $info.provider = if ($config.provider) { [string]$config.provider } elseif ($config.nextdns) { 'nextdns' } else { 'custom' }
        $info.name = if ($config.name) { [string]$config.name } elseif ($config.nextdns) { 'NextDNS' } else { [string]$config.label }
        $info.id = [string]$config.id; $info.device = [string]$config.device
        if ($config.nextdns) { $info.note = [string]$(if ($saved.DnsServers) { $saved.DnsServers } else { $saved.NextDnsServers }) }
        if ($config.relay) {
            $info.relay = [string]$config.relay
            $catalog = Get-DnsCatalog
            $info.over = @($config.over | Where-Object { $_ -and $catalog.Contains($_) } | ForEach-Object { $catalog[$_].name -replace ',.*$','' } | Select-Object -Unique) -join ', '
        }
        $checked = 0L
        $null = [long]::TryParse([string]$saved.DnsCheckedAt,[ref]$checked)
        $proxied = Test-DnsProxied $config $now
        $ours = $proxied -or ($now -and $now -notmatch '^(10\.64\.0\.1|100\.64\.0\.\d+)$' -and ($config.nextdns -or $now -eq (@($config.servers) -join ';')))
        $info.health = if ($null -eq $now) { 'waiting' }
            elseif ((Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue).State -ne 'Running') { 'stopped' }
            elseif (!$ours) { 'applying' }
            elseif ($saved.DnsHealth -and [math]::Abs($time-$checked) -lt 200000) { [string]$saved.DnsHealth } else { 'checking' }
        # Hopscura's DNS service has no unencrypted path.
        if ($config.proxy -and $ours) {
            # Windows also answers while dnsproxy starts. It is only named once dnsproxy did not work.
            $info.via = if ($proxied -or $saved.DnsVia -eq 'windows') { [string]$saved.DnsVia } else { '' }
            if ($proxied) { $info.servers = @($config.servers) -join ';' }
        }
        if ($ours) { $info.encrypted = if ($config.relay -or $proxied) { $info.health -ne 'stopped' } else { Test-DnsEncrypted $now ([string]$config.template) } }
    }
    if ($until -gt $time -and $config) { $info.pausedUntil = $until; $info.health = 'paused'; $info.encrypted = $false }
    return $info
}

function Format-DnsState {
    $i = Get-DnsInfo
    $text = $i.name + $(if ($i.id) { " $($i.id)" })
    if ($i.provider -eq 'obscura') {
        if ($i.health -eq 'waiting') { return 'Windows default (Obscura disconnected)' }
        if ($i.servers -match '^100\.64\.0\.') { $text = 'Obscura with content blocking' }
    } elseif ($i.encrypted) { $text += ', encrypted' + $(if ($i.via -eq 'quic') { ' over QUIC' } elseif ($i.via -eq 'tls') { ' over TLS' } elseif ($i.via -eq 'windows') { ' by Windows' }) }
    $state = switch ($i.health) {
        'ok' { 'active' } 'checking' { 'active' } 'waiting' { 'applies on connect' } 'applying' { 're-applying' }
        'paused' { "filter paused until $([DateTimeOffset]::FromUnixTimeMilliseconds($i.pausedUntil).LocalDateTime.ToString('HH:mm'))" }
        'failing' { 'NOT ANSWERING' } 'stopped' { 'background task stopped, set it again' }
    }
    return "$text  [$state]" + $(if ($i.note) { "  servers: $($i.note)" })
}

# Deleting the key needs write access to its parent, which can be refused. Empty it then, so removal can finish.
function Remove-MachineState {
    if (!(Test-Path -LiteralPath $StateKey)) { return }
    try { Remove-Item -LiteralPath $StateKey -Recurse -Force -ErrorAction Stop }
    catch { foreach ($name in @((Get-Item -LiteralPath $StateKey).Property)) { Remove-ItemProperty -LiteralPath $StateKey -Name $name -Force -ErrorAction Stop } }
}

# -KeepRule: another provider follows. Until then Mullvad's DNS inside the VPN answers.
function Remove-CustomDns([switch]$KeepRule) {
    $config = Get-DnsTaskConfig
    $task = Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
    if ($task) { Stop-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue }
    # Away from the old servers before their encryption goes. Otherwise Windows would ask them in plain text for a moment.
    if (Test-Path -LiteralPath $NrptKey) {
        $default = @(if (!$KeepRule) { Get-ObscuraAdapterDns })
        if (!$default.Count) { $default = @($TunnelDns) }
        Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value ($default -join ';')
        Clear-DnsClientCache
    }
    if ($config -and $config.doh) {
        foreach ($d in @($config.doh)) {
            if ($d.prev) {
                Set-DnsClientDohServerAddress -ServerAddress $d.ip -DohTemplate $d.prev.template -AutoUpgrade ([bool]$d.prev.auto) -AllowFallbackToUdp ([bool]$d.prev.fallback) -ErrorAction SilentlyContinue | Out-Null
            } else { Remove-DnsClientDohServerAddress -ServerAddress $d.ip -ErrorAction SilentlyContinue }
        }
    }
    if ($config -and $config.nextdns) {
        # NextDNS entries (anycast and nearest servers) all use the profile's template, which Windows never ships.
        Get-DnsClientDohServerAddress -ErrorAction SilentlyContinue | Where-Object { $_.DohTemplate -eq $config.template } |
            ForEach-Object { Remove-DnsClientDohServerAddress -ServerAddress $_.ServerAddress -ErrorAction SilentlyContinue }
    }
    # The task last: it holds what has to be undone, so after a failure this can run again.
    if ($task) { Unregister-ScheduledTask -TaskName $DnsTaskName -Confirm:$false }
    if (Test-Path -LiteralPath $StateKey) {
        Remove-ItemProperty -LiteralPath $StateKey -Name NextDnsServers,NextDnsUpdated,DnsServers,DnsHealth,DnsCheckedAt,DnsPausedUntil,DnsError,DnsVia -ErrorAction SilentlyContinue
    }
}

# Obscura's own DNS, with a second try. Says what went wrong when neither worked.
function Reset-Dns {
    foreach ($try in 1,2) { try { Remove-CustomDns; return '' } catch { $why = $_.Exception.Message } }
    return $why
}

function Register-DnsKeeper([string]$Script,$Description) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($Script))
    $action = New-ScheduledTaskAction -Execute "$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\powershell.exe" -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew
    $text = ConvertTo-Json -Compress -Depth 5 $Description
    Register-ScheduledTask -TaskName $DnsTaskName -Description $text -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName $DnsTaskName
}

# The SYSTEM task's script. Its settings travel as encoded data, never as code.
# It only changes Obscura's own rule, and only while that rule exists (Obscura connected).
# NextDNS's anycast addresses can route far away (e.g. Madrid from Amsterdam), so after every (re)connect it does what
# ping.nextdns.io does: fetches the servers near the VPN exit, times a TCP connection to each and uses the two fastest,
# preferring two hosting companies. Anycast is the fallback.
# Lookups are checked every minute. A provider that stops answering is reported, never replaced with plain DNS.
# With dnsproxy: each way to reach the provider is tried in turn, best first, and Windows' own DNS over HTTPS is the last one.
# Windows answers while dnsproxy starts and at once when it stops. While Windows answers, dnsproxy gets a new chance every minute.
function New-DnsKeeperScript($Config) {
    $data = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Config -Compress -Depth 6)))
    return @'
$c = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('__DATA__')) | ConvertFrom-Json
$k = $c.nrpt; $state = $c.state; $base = @($c.servers)
$curl = Join-Path $env:SystemRoot 'System32\curl.exe'
$current = ''; $fails = 0; $lastCheck = Get-Date
function Now { [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() }
function Save($n,$v) {
    if (!(Test-Path -LiteralPath $state)) { $null = New-Item -Path $state -Force }
    Set-ItemProperty -LiteralPath $state -Name $n -Value ([string]$v)
}
function Point($servers) { Set-ItemProperty -LiteralPath $k -Name GenericDNSServers -Value $servers; Clear-DnsClientCache }
function Measure-Edge($ip) {
    $t = @(foreach ($i in 1..3) {
        $o = & $curl -q -s -o NUL -m 4 -w '%{time_connect}' --resolve "dns.nextdns.io:443:$ip" 'https://dns.nextdns.io/' 2>$null
        if ($LASTEXITCODE -eq 0 -and $o) { [double]::Parse($o,[Globalization.CultureInfo]::InvariantCulture)*1000 }
    })
    if ($t.Count -ge 2) { return (@($t | Sort-Object))[1] }
}
function Select-Edges {
    try { $list = @((& $curl -q -s -m 8 'https://dns.nextdns.io/servers') -join '' | ConvertFrom-Json) } catch { return }
    $res = @(foreach ($s in ($list | Select-Object -First 10)) {
        $ip = @($s.ips | Where-Object { $_ -match '^\d+(\.\d+){3}$' })[0]
        if (!$ip) { continue }
        $ms = Measure-Edge $ip
        if ($null -ne $ms) {
            $name = ([string]$s.hostname) -replace '-\d+\.edge\.nextdns\.io$',''
            [pscustomobject]@{IP=$ip; Ms=[math]::Round($ms); Name=$name; Company=$name.Split('-')[0]}
        }
    })
    $sorted = @($res | Sort-Object Ms)
    if (!$sorted.Count) { return }
    $second = $sorted | Where-Object { $_.Company -ne $sorted[0].Company } | Select-Object -First 1
    if (!$second) { $second = $sorted | Select-Object -Skip 1 -First 1 }
    @($sorted[0],$second) | Where-Object { $_ }
}
function Set-Doh($ip) {
    $a = @{ServerAddress=$ip; DohTemplate=$c.template; AllowFallbackToUdp=$false; AutoUpgrade=$true}
    if (Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue) { $null = Set-DnsClientDohServerAddress @a } else { $null = Add-DnsClientDohServerAddress @a }
}
function Test-Lookup {
    # A name that does not exist still proves the server answered.
    try { $null = Resolve-DnsName "$([guid]::NewGuid().ToString('N')).$($c.probe)" -Type A -DnsOnly -QuickTimeout -ErrorAction Stop; return $true }
    catch { return ($_.Exception.NativeErrorCode -in 9003,9501) }
}
$ways = @(); $way = -1; $retry = [datetime]::MaxValue
if ($c.proxy) { try { Add-Type -Path $c.proxy.code -ReferencedAssemblies System,System.Core; $ways = @($c.proxy.ways) } catch { Save DnsVia windows } }
# Slow counts as no answer: then QUIC failed and only its own fallback answered.
function Test-Proxy { [Hopscura.DnsProxy]::Answers("$([guid]::NewGuid().ToString('N')).$($c.probe)",$c.proxy.at,53,1900) }
# Starts at way number $from and returns the number of the first that works. -1: none, so Windows keeps answering.
function Use-Proxy($servers,[int]$from) {
    for ($i = $from; $i -lt $ways.Count; $i++) {
        $w = $ways[$i]
        try {
            [Hopscura.DnsProxy]::Start($c.proxy.exe,$c.proxy.at,53,[string[]]@($servers),$w.via,[string]$w.name,$w.host,$w.path)
            foreach ($n in 1..2) { if (Test-Proxy) { Save DnsVia $w.via; return $i } }
        } catch {}
    }
    try { [Hopscura.DnsProxy]::Stop() } catch {}
    Save DnsVia windows
    return -1
}
if ($c.relay) {
    try {
        Add-Type -Path $c.relay.file -ReferencedAssemblies System,System.Core
        $up = @(foreach ($x in $c.relay.up) {
            $u = New-Object Hopscura.DnsUpstream
            $u.Key = [string]$x.k; $u.Addresses = [string[]]@($x.a); $u.Tls = [string]$x.t; $u.Target = [string]$x.o
            $u
        })
        [Hopscura.DnsRelay]::Start($base[0],53,$up,[string[]]@($c.relay.relays),($c.relay.mode -eq 'spread'),[Convert]::FromBase64String($c.relay.key))
    } catch { Save DnsError $_.Exception.Message; exit 1 }
}
while ($true) {
    try {
        $until = 0L
        $null = [long]::TryParse([string](Get-ItemProperty -LiteralPath $state -Name DnsPausedUntil -ErrorAction SilentlyContinue).DnsPausedUntil,[ref]$until)
        $left = $until-(Now)
        $paused = $left -gt 0 -and $left -le 3660000
        if ($c.temp -and !$paused) {
            if (Test-Path -LiteralPath $k) {
                $nic = Get-NetAdapter | Where-Object { $_.InterfaceDescription -like 'Obscura*' -or $_.Name -like 'Obscura*' } | Select-Object -First 1
                $own = @((Get-DnsClientServerAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4).ServerAddresses)
                if ($own.Count) { Point ($own -join ';') }
            }
            Unregister-ScheduledTask -TaskName $c.task -Confirm:$false
            return
        }
        $v = (Get-ItemProperty -LiteralPath $k -Name GenericDNSServers -ErrorAction Stop).GenericDNSServers
        if ($paused) {
            if ($v -ne $c.plain) { Point $c.plain }
            $current = ''
        } elseif ($v -ne $current) {
            $ips = $base; $note = ''
            if ($c.nextdns) {
                Start-Sleep -Seconds 1
                $edges = @(Select-Edges)
                if ($edges.Count) { $ips = @($edges.IP); $note = ($edges | ForEach-Object { "$($_.Name) $($_.Ms) ms" }) -join ', ' } else { $note = 'anycast fallback' }
                foreach ($ip in $ips) { Set-Doh $ip }
                Get-DnsClientDohServerAddress | Where-Object { $_.DohTemplate -eq $c.template -and $_.ServerAddress -notin ($ips + $base) } |
                    ForEach-Object { Remove-DnsClientDohServerAddress -ServerAddress $_.ServerAddress -ErrorAction SilentlyContinue }
            }
            $current = $ips -join ';'
            if ($v -ne $current) { Point $current }
            Save DnsServers $note
            if ($ways.Count) {
                $retry = (Get-Date).AddSeconds(60)
                $way = Use-Proxy $ips 0
                if ($way -ge 0) { $current = $c.proxy.at; Point $current }
            }
            $fails = 0
            $lastCheck = (Get-Date).AddSeconds(-57)
        } elseif ($way -ge 0 -and ![Hopscura.DnsProxy]::Running) {
            # Started again right away, unless it only just started.
            $again = (Get-Date) -ge $retry; $way = -1; $retry = (Get-Date).AddSeconds(60); $current = $ips -join ';'
            Point $current
            if ($again) {
                $way = Use-Proxy $ips 0
                if ($way -ge 0) { $current = $c.proxy.at; Point $current }
            } else { Save DnsVia windows }
        } elseif ($ways.Count -and $way -lt 0 -and (Get-Date) -ge $retry) {
            $retry = (Get-Date).AddSeconds(60)
            $way = Use-Proxy $ips 0
            if ($way -ge 0) { $current = $c.proxy.at; Point $current; $fails = 0; $lastCheck = (Get-Date).AddSeconds(-57) }
        } elseif (((Get-Date) - $lastCheck).TotalSeconds -ge 60) {
            $lastCheck = Get-Date
            if ($(if ($way -ge 0) { Test-Proxy } else { Test-Lookup })) { $fails = 0; Save DnsHealth ok; Save DnsCheckedAt (Now) }
            else {
                $fails++
                if ($fails -ge 2 -and $way -ge 0) {
                    # Windows answers first, then the next way gets its chance.
                    $next = $way+1; $way = -1; $fails = 0; $retry = (Get-Date).AddSeconds(60); $current = $ips -join ';'
                    Point $current
                    $way = Use-Proxy $ips $next
                    if ($way -ge 0) { $current = $c.proxy.at; Point $current }
                } elseif ($fails -ge 2 -and $c.nextdns -and $current -ne ($base -join ';')) {
                    $ips = $base; $current = $base -join ';'; $fails = 0
                    Point $current
                    Save DnsServers 'anycast fallback (nearest servers stopped answering)'
                } elseif ($fails -ge 2) { Save DnsHealth failing; Save DnsCheckedAt (Now) }
                if ($fails) { $lastCheck = (Get-Date).AddSeconds(-45) }
            }
        }
    } catch {}
    Start-Sleep -Seconds 2
}
'@.Replace('__DATA__',$data)
}

# What the task needs to run Hopscura's own DNS service, or nothing when Windows can use the provider itself.
function New-DnsRelayConfig($Choice) {
    if (!$Choice.relay) { return $null }
    $relays = @(); $key = ''
    if ($Choice.relay -eq 'oblivious') { $data = Get-ObliviousDns; $relays = $data.relays; $up = $data.targets }
    else {
        $catalog = Get-DnsCatalog
        $up = @(foreach ($id in $Choice.over) { @{k=$id; a=$catalog[$id].servers; t=$catalog[$id].tls} })
    }
    if ($Choice.relay -eq 'spread') {
        # Decides which provider gets which site. Kept, so that a site stays with its provider.
        $key = [string](Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue).DnsSpreadKey
        if ($key -notmatch '\A[A-Za-z0-9+/]{43}=\z') {
            $bytes = New-Object byte[] 32
            $random = [Security.Cryptography.RandomNumberGenerator]::Create(); $random.GetBytes($bytes); $random.Dispose()
            $key = [Convert]::ToBase64String($bytes); Set-DnsState DnsSpreadKey $key
        }
    }
    return @{file=$DnsRelayFile; mode=$Choice.relay; key=$key; relays=@($relays); up=@($up)}
}

# The ways dnsproxy can reach a provider, best first. None when only Windows can do it, for example at an unusual port.
function Get-DnsProxyWays($Choice) {
    if ($Choice.relay -or !$Choice.template -or $Choice.template -notmatch '\Ahttps://([A-Za-z0-9.-]+)(/[A-Za-z0-9._~/%-]*)(\{\?dns\})?\z') { return }
    $server = $Matches[1]; $path = $Matches[2]
    if (Test-LocalServers $Choice.servers) { return }                 # Outside the VPN, where dnsproxy may not go
    $quic = if ($Choice.provider -in 'nextdns','controld') { if (!$Choice.device) { $Choice.tls } }   # A device name is only sent over HTTPS
        elseif ($Choice.provider -match '\A(controld-|adguard|quad9|nextdns-free)') { $Choice.tls }
    if ($quic) { @{via='quic'; name=$quic; host=$server; path=$path} }
    @{via='https'; name=''; host=$server; path=$path}
    # A custom address says nothing about DNS over TLS.
    if ($Choice.tls -and !$Choice.device -and $Choice.provider -ne 'custom') { @{via='tls'; name=$Choice.tls; host=''; path=''} }
}

function New-DnsProxyConfig($Choice) {
    $ways = @(Get-DnsProxyWays $Choice)
    if ($ways.Count -and (Test-Path -LiteralPath $DnsProxyCode) -and (Test-Path -LiteralPath $DnsRelayFile) -and (Test-Path -LiteralPath $DnsProxyProgram)) {
        return @{code=@($DnsProxyCode,$DnsRelayFile); exe=$DnsProxyProgram; at=$DnsRelayAddress; ways=$ways}
    }
}

function New-DnsKeeperConfig($Choice) {
    @{proxy=(New-DnsProxyConfig $Choice); nrpt=$NrptKey; state=$StateKey; task=$DnsTaskName; plain=$TunnelDns; servers=@($Choice.servers); template=[string]$Choice.template
        nextdns=($Choice.provider -eq 'nextdns'); temp=($Choice.provider -eq 'temp'); relay=(New-DnsRelayConfig $Choice); probe=$(if ($Choice.provider -eq 'nextdns') { 'test.nextdns.io' } else { 'example.com' })}
}

# -NoWait: do not wait for NextDNS's nearest servers. Anycast is used until they are chosen.
function Set-Dns($Choice,[switch]$NoWait) {
    if ($Choice.provider -eq 'obscura') {
        $problem = Reset-Dns
        if ($problem) { throw "Obscura's own DNS could not be put back. Try again. $problem" }
        Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green
        return
    }
    if ($Choice.template -and !(Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue)) {
        throw 'Encrypted DNS needs Windows 11 or Windows Server 2022. This version of Windows cannot do DNS over HTTPS.'
    }
    if ($Choice.relay -and !(Test-Path -LiteralPath $DnsRelayFile)) { throw 'This needs the background helper. Open the Hopscura app and choose Set up helper first.' }
    Assert-DnsAllowed $Choice.provider $Choice.servers
    $want = @($Choice.servers) -join ';'
    $description = @{ver=2; label=$Choice.name; name=$Choice.name; provider=$Choice.provider; id=$Choice.id; device=$Choice.device
        servers=@($Choice.servers); template=$Choice.template; nextdns=($Choice.provider -eq 'nextdns'); relay=[string]$Choice.relay; over=@($Choice.over); proxy=[bool](New-DnsProxyConfig $Choice); doh=@()}
    try {
        Remove-CustomDns -KeepRule
        if ($Choice.template) {
            foreach ($ip in $Choice.servers) {
                $old = Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue
                $prev = if ($old) { @{template=$old.DohTemplate; auto=[bool]$old.AutoUpgrade; fallback=[bool]$old.AllowFallbackToUdp} } else { $null }
                if ($old) { Set-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Choice.template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
                else { Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Choice.template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
                $description.doh += @{ip=$ip; prev=$prev}
            }
        }
        # Hopscura's own DNS service takes a moment to start. The task switches to it then. Until that, Mullvad's DNS inside the VPN answers.
        if (Test-Path -LiteralPath $NrptKey) { Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value $(if ($Choice.relay) { $TunnelDns } else { $want }) }
        Clear-DnsClientCache
        Register-DnsKeeper (New-DnsKeeperScript (New-DnsKeeperConfig $Choice)) $description
        if ($Choice.relay -and !$NoWait -and (Test-Path -LiteralPath $NrptKey)) {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            while ((Get-NrptServers) -ne $want) {
                $problem = (Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue).DnsError
                if ($problem) { throw "Hopscura's DNS service did not start. $problem" }
                if ($clock.Elapsed.TotalSeconds -gt 25) { throw "Hopscura's DNS service did not start." }
                Start-Sleep -Milliseconds 300
            }
            Clear-DnsClientCache
        }
    } catch {
        # Half-applied DNS would leave plain lookups going to an encrypted provider. Put Obscura's own back.
        $why = $_.Exception.Message
        $problem = Reset-Dns
        foreach ($d in $description.doh) {
            if ($d.prev) { Set-DnsClientDohServerAddress -ServerAddress $d.ip -DohTemplate $d.prev.template -AutoUpgrade $d.prev.auto -AllowFallbackToUdp $d.prev.fallback -ErrorAction SilentlyContinue | Out-Null }
            else { Remove-DnsClientDohServerAddress -ServerAddress $d.ip -ErrorAction SilentlyContinue }
        }
        if ($problem) { throw "Could not change DNS, or put Obscura's own back. Choose Obscura DNS to try again. $why" }
        throw "Could not change DNS, so Obscura's own is back in use. $why"
    }
    Write-Host "DNS set: $($Choice.name)" -ForegroundColor Green
    if ($Choice.provider -eq 'nextdns' -and !$NoWait -and (Test-Path -LiteralPath $NrptKey)) {
        Write-Host 'Finding the nearest NextDNS servers through the VPN...'
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do { Start-Sleep -Milliseconds 500; $picked = (Get-ItemProperty -LiteralPath $StateKey -Name DnsServers -ErrorAction SilentlyContinue).DnsServers }
        while (!$picked -and $clock.Elapsed.TotalSeconds -lt 30)
        if ($picked) { Write-Host "Using: $picked" } else { Write-Warning 'Still choosing servers. Check the DNS line in the menu in a moment.' }
    }
    Write-Host "A background task ('$DnsTaskName', runs as SYSTEM) re-applies it after Obscura reconnects."
}

function Test-SameDns($Choice) {
    $config = Get-DnsTaskConfig
    if ($Choice.provider -eq 'obscura') { return !$config }
    return [bool]($config -and $config.ver -ge 2 -and !$config.temp -and $config.provider -eq $Choice.provider -and
        [string]$config.relay -eq [string]$Choice.relay -and (@($config.over) -join ',') -eq (@($Choice.over) -join ',') -and
        [string]$config.template -eq $Choice.template -and (@($config.servers) -join ';') -eq (@($Choice.servers) -join ';'))
}

# A profile's DNS, applied once its connection is verified. Returns what went wrong, if anything.
function Use-ProfileDns {
    if (!$ProfileDns) { return '' }
    try {
        $choice = Resolve-DnsChoice $ProfileDns
        Assert-DnsAllowed $choice.provider $choice.servers
        if (!(Test-SameDns $choice)) { $null = Set-Dns $choice -NoWait }
        return ''
    } catch {
        Write-Warning "DNS: $($_.Exception.Message)"
        return [string]$_.Exception.Message
    }
}

# The task holds the DNS service or dnsproxy it started with. After an update, start it again with the new one.
function Restart-DnsRelay {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return }
    if (!$config.relay) {
        if (!$config.template) { return }
        $choice = Resolve-DnsChoice @{provider=[string]$config.provider; id=[string]$config.id; device=[string]$config.device}
        # Custom servers may have been approved but not chosen since.
        if (@(Get-DnsProxyWays $choice).Count -and (Test-SameDns $choice)) { Set-Dns $choice -NoWait }
        return
    }
    # Left-out providers fall back to the saved list, then to the usual ones.
    $listed = Get-ListedDns; $over = @($config.over | Where-Object { $_ -in $listed })
    Set-Dns (Resolve-DnsChoice @{provider=[string]$config.provider; providers=$(if ($over.Count -ge 2) { $over -join ',' })}) -NoWait
}

# Tasks registered by 1.0.0 do not report health and cannot pause. Register them again with the same servers.
function Update-DnsTask {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.ver -ge 2) { return }
    if ($config.nextdns) {
        if ($config.template -notmatch '\Ahttps://dns\.nextdns\.io/([0-9a-z]{6})(?:/([A-Za-z0-9\-]+))?\z') { return }
        Set-Dns (Resolve-DnsChoice @{provider='nextdns'; id=$Matches[1]; device=([string]$Matches[2] -replace '--',' ')}) -NoWait
        return
    }
    $template = if ($config.doh) { [string](Get-DnsClientDohServerAddress -ServerAddress @($config.servers)[0] -ErrorAction SilentlyContinue).DohTemplate } else { '' }
    Save-CustomDns @($config.servers) $template
    Set-Dns (Resolve-DnsChoice @{provider='custom'}) -NoWait
}

function Save-CustomDns($Servers,[string]$Template) {
    $checked = Test-CustomDns $Servers $Template
    Set-DnsState DnsCustom (ConvertTo-Json $checked -Compress)
}

# Pausing uses Mullvad's unfiltered DNS inside the tunnel, so lookups stay in the VPN. The task ends the pause.
function Suspend-DnsFilter([int]$Minutes = 5) {
    if ($Minutes -lt 1 -or $Minutes -gt 60) { throw 'Pause for 1 to 60 minutes.' }
    if (!(Test-Path -LiteralPath $NrptKey)) { throw 'Connect Obscura first.' }
    Update-DnsTask
    if (!(Get-DnsTaskConfig)) {
        if ((Get-NrptServers) -notmatch '^100\.64\.0\.') { throw 'There is no DNS filter to pause.' }
        $temp = @{provider='temp'; servers=@(); template=''}
        Set-DnsState DnsPausedUntil ([DateTimeOffset]::UtcNow.AddMinutes($Minutes).ToUnixTimeMilliseconds())
        Register-DnsKeeper (New-DnsKeeperScript (New-DnsKeeperConfig $temp)) @{ver=2; temp=$true; label='Filter paused'}
    }
    Set-DnsState DnsPausedUntil ([DateTimeOffset]::UtcNow.AddMinutes($Minutes).ToUnixTimeMilliseconds())
    Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value $TunnelDns
    Clear-DnsClientCache
    Write-Host "DNS filter paused for $Minutes min. Lookups use Mullvad DNS inside the VPN." -ForegroundColor Yellow
}

function Resume-DnsFilter {
    if (!(Get-DnsTaskConfig)) { return }
    Set-DnsState DnsPausedUntil 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-NrptServers) -eq $TunnelDns -and $clock.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 400 }
    if ((Get-NrptServers) -eq $TunnelDns) { throw 'The DNS filter did not come back. Lookups still use Mullvad DNS inside the VPN. Choose your DNS provider again.' }
    Write-Host 'DNS filter is back on.' -ForegroundColor Green
}

function Test-DnsWorks {
    foreach ($i in 1..5) {
        Clear-DnsClientCache
        try { $null = Resolve-DnsName 'example.com' -Type A -DnsOnly -QuickTimeout -ErrorAction Stop; return $true } catch { Start-Sleep -Milliseconds 700 }
    }
    return $false
}

# ---- Direct lookups, to measure a provider or to learn which servers it uses. They skip Windows' DNS settings.
function New-DnsQuery([string]$Name) {
    $bytes = [Collections.Generic.List[byte]]::new()
    $bytes.AddRange([byte[]]((Get-Random -Maximum 256),(Get-Random -Maximum 256),1,0,0,1,0,0,0,0,0,0))
    foreach ($label in $Name.Split('.')) { $bytes.Add([byte]$label.Length); $bytes.AddRange([Text.Encoding]::ASCII.GetBytes($label)) }
    $bytes.AddRange([byte[]](0,0,1,0,1))
    return ,$bytes.ToArray()
}

function Read-StreamBytes($Stream,[int]$Count) {
    $buffer = New-Object byte[] $Count
    $done = 0
    while ($done -lt $Count) {
        $read = $Stream.Read($buffer,$done,$Count-$done)
        if ($read -le 0) { throw 'The DNS server closed the connection.' }
        $done += $read
    }
    return ,$buffer
}

# Several lookups over one DNS over TLS connection. Returns the time of each in ms. The connection itself is not counted.
function Measure-TlsLookup([string]$Server,[string]$TlsName,[string[]]$Names,[string]$Source) {
    $local = [Net.IPEndPoint]::new($(if ($Source) { [Net.IPAddress]::Parse($Source) } else { [Net.IPAddress]::Any }),0)
    $client = [Net.Sockets.TcpClient]::new($local)
    try {
        $client.NoDelay = $true; $client.ReceiveTimeout = 3000; $client.SendTimeout = 3000
        $pending = $client.BeginConnect($Server,853,$null,$null)
        if (!$pending.AsyncWaitHandle.WaitOne(3000)) { throw 'The DNS server did not answer.' }
        $client.EndConnect($pending)
        $tls = [Net.Security.SslStream]::new($client.GetStream(),$false)
        # Some providers only accept TLS 1.3 (12288), which Windows has since version 11.
        $versions = if ([Environment]::OSVersion.Version.Build -ge 20348) { 3072 -bor 12288 } else { 3072 }
        $tls.AuthenticateAsClient($TlsName,$null,[Security.Authentication.SslProtocols]$versions,$false)
        foreach ($name in $Names) {
            $query = New-DnsQuery $name
            $frame = [byte[]](@([byte]($query.Length -shr 8),[byte]($query.Length -band 255)) + $query)
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $tls.Write($frame,0,$frame.Length); $tls.Flush()
            $size = Read-StreamBytes $tls 2
            $reply = Read-StreamBytes $tls ($size[0]*256 + $size[1])
            if ($reply[0] -ne $query[0] -or $reply[1] -ne $query[1]) { throw 'Unexpected DNS reply.' }
            $clock.Elapsed.TotalMilliseconds
        }
    } finally { $client.Dispose() }
}

function Measure-PlainLookup([string]$Server,[string[]]$Names,[string]$Source) {
    $client = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Parse($Source),0))
    try {
        $client.Client.ReceiveTimeout = 3000
        $client.Connect($Server,53)
        foreach ($name in $Names) {
            $query = New-DnsQuery $name
            $from = [Net.IPEndPoint]::new([Net.IPAddress]::Any,0)
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $null = $client.Send($query,$query.Length)
            do { $reply = $client.Receive([ref]$from) } while ($reply[0] -ne $query[0] -or $reply[1] -ne $query[1])
            $clock.Elapsed.TotalMilliseconds
        }
    } finally { $client.Dispose() }
}

# Providers share servers between their filters, so one row each is enough.
function Invoke-DnsSpeedTest {
    $source = Get-TunnelSource
    $state = Get-ObscuraState
    $config = Get-DnsTaskConfig
    $next = '45.90.28.0'
    # Not Hopscura's own listener, which answers for dnsproxy and takes no DNS over TLS.
    if ($config.nextdns) { $live = [string](Get-NrptServers); if ($live -match '^\d+(\.\d+){3}(;|$)' -and $live -notmatch '^1(0|00)\.64\.' -and $live -ne $DnsRelayAddress) { $next = $live.Split(';')[0] } }
    $targets = @(
        @('obscura','Obscura DNS',$TunnelDns,''), @('cloudflare','Cloudflare','1.1.1.1','cloudflare-dns.com'), @('controld','Control D','76.76.2.11','p0.freedns.controld.com'),
        @('nextdns','NextDNS',$next,'dns.nextdns.io'), @('dnssb','DNS.SB','185.222.222.222','dot.sb'), @('adguard','AdGuard DNS','94.140.14.14','dns.adguard-dns.com'),
        @('quad9','Quad9','9.9.9.9','dns.quad9.net'))
    $names = @('example.com') * 6
    $n = 0
    $rows = @(foreach ($t in $targets) {
        Test-Cancel
        $n++
        Write-Status 'dnstesting' @{visit=$n; of=$targets.Count; name=$t[1]}
        $times = @()
        try { $times = @(if ($t[3]) { Measure-TlsLookup $t[2] $t[3] $names $source } else { Measure-PlainLookup $t[2] $names $source }) } catch { Write-Verbose $_.Exception.Message }
        # The first lookup can include the provider's own fetch.
        $kept = @($times | Select-Object -Skip 1)
        [pscustomobject]@{provider=$t[0]; name=$t[1]; ms=$(if ($kept.Count) { [math]::Round((Get-Median $kept),1) }); failed=($names.Count-$times.Count)}
    })
    $rows = @($rows | Sort-Object @{Expression={ if ($null -ne $_.ms) { $_.ms } else { 1e9 } }})
    Save-LocalValue 'DnsBenchmark' (ConvertTo-Json @{time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); city=[string]$state.Exit.city_name; server=[string]$state.Exit.provider_id; rows=$rows} -Compress -Depth 4)
    return $rows
}

# Which servers does the chosen provider really look names up from? They differ from the addresses you configure.
function Get-DnsProviderServers {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return }
    try {
        $server = @($config.servers)[0]
        $live = [string](Get-NrptServers)
        if ($config.nextdns -and $live -and $live -ne $DnsRelayAddress) { $server = $live.Split(';')[0] }
        $tls = if ($config.nextdns) { 'dns.nextdns.io' }
            elseif ($config.relay) { '' }
            elseif ($config.provider -and $config.provider -ne 'custom') { (Resolve-DnsChoice $config).tls }
            elseif ($config.template) { ([uri]([string]$config.template -replace '\{.*$','')).Host }
        if ((!$tls -and !$config.relay) -or $server -eq $TunnelDns) { return }
        $token = -join (1..24 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
        $names = @("$token.dnsleak.am.i.mullvad.net","$token.dnsleak.am.i.mullvad.net")
        # Through Hopscura's DNS service, this name goes to the same provider as the name in the check itself.
        $null = if ($config.relay) { Measure-PlainLookup $server $names '127.0.0.1' } else { Measure-TlsLookup $server $tls $names '' }
        Start-Sleep -Milliseconds 1000
        Read-Json "https://am.i.mullvad.net/dnsleak/$token" | Where-Object { $_ }
    } catch { Write-Verbose $_.Exception.Message }
}

function Test-CurrentDns {
    if (Test-DnsWorks) { Write-Host 'Lookups work (example.com resolved).' -ForegroundColor Green } else { Write-Warning 'Lookups failed.' }
    $config = Get-DnsTaskConfig
    if (!$config.nextdns) { return }
    $json = (& "$env:SystemRoot\System32\curl.exe" -q -s -L -m 10 https://test.nextdns.io) -join ''
    try {
        $o = $json | ConvertFrom-Json
        if ($o.status -eq 'ok') {
            Write-Host "NextDNS check: in use, protocol $($o.protocol), $(if ($o.profile) { 'your profile is applied' } else { 'no profile' }), server $($o.server)"
        } else { Write-Host "NextDNS check: not using NextDNS (status $($o.status))." }
    } catch { Write-Host 'NextDNS check: no answer.' }
}

function Get-SavedNextDns {
    $item = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    if ($item -and $item.NextDnsProfile -match '^[0-9a-z]{6}$') {
        return [pscustomobject]@{Profile=[string]$item.NextDnsProfile; Device=[string]$item.NextDnsDevice}
    }
    # Set up before profiles were saved: recover it from the active encrypted DNS entry. Windows 10 does not have this command.
    $entry = try { Get-DnsClientDohServerAddress -ServerAddress '45.90.28.0' -ErrorAction SilentlyContinue } catch {}
    if ($entry -and $entry.DohTemplate -match '^https://dns\.nextdns\.io/([0-9a-z]{6})(?:/([A-Za-z0-9\-]+))?$') {
        return [pscustomobject]@{Profile=$Matches[1]; Device=[string]$Matches[2]}
    }
}

function Save-DnsId($Choice) {
    if ($Choice.provider -eq 'nextdns') { Save-LocalValue NextDnsProfile $Choice.id; Save-LocalValue NextDnsDevice $Choice.device }
    elseif ($Choice.provider -eq 'controld') { Save-LocalValue ControlDResolver $Choice.id; Save-LocalValue ControlDDevice $Choice.device }
    elseif ($Choice.provider -eq 'spread') { Save-LocalValue DnsSpread ($Choice.over -join ',') }
}

# -DnsAction, used by the app and the Stream Deck key. -DnsSpec is JSON, or base64 of it for an elevated command line.
function Invoke-DnsAction([string]$Name,[string]$Spec) {
    if ($Spec.Length -gt 4000) { throw 'The DNS request is too long.' }
    if ($Spec -and $Spec[0] -ne '{') { $Spec = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Spec)) }
    $data = if ($Spec) { $Spec | ConvertFrom-Json } else { [pscustomobject]@{} }
    $text = ''
    $ok = $true
    switch ($Name) {
        { $_ -in 'set','custom' } {
            Assert-DnsAllowed ([string]$data.provider) $(if ($Name -eq 'custom') { $data.servers })
            if ($Name -eq 'custom') { Save-CustomDns @($data.servers) ([string]$data.template); $data = @{provider='custom'} }
            $choice = Resolve-DnsChoice $data
            Set-Dns $choice
            Save-DnsId $choice
            $text = if ($choice.provider -eq 'obscura') { 'DNS is back to Obscura''s own.' } else { "DNS set to $($choice.name)." }
            if (Test-Path -LiteralPath $NrptKey) {
                $ok = Test-DnsWorks
                if (!$ok) { $text = "$($choice.name) is set, but lookups are failing. Choose another provider, or Obscura DNS to restore it." }
            } else { $text += ' It applies when Obscura connects.' }
        }
        'pause' {
            $minutes = if ([string]$data.minutes -match '\A[0-9]{1,2}\z') { [int]$data.minutes } else { 5 }
            Suspend-DnsFilter $minutes
            $text = "DNS filter paused for $minutes min."
        }
        'resume' { Resume-DnsFilter; $text = 'DNS filter is back on.' }
        'blocking' {
            $value = [ordered]@{}
            foreach ($k in 'ad','tracker','malware','adult','gambling','socialMedia') { $value[$k] = $data.$k -is [bool] -and $data.$k }
            $null = Invoke-ObscuraService @{setDnsContentBlock=@{value=$value}}
            $text = 'Content blocking saved.'
        }
        'speed' {
            $rows = @(Invoke-DnsSpeedTest)
            $rows | Format-Table name,ms,failed -AutoSize | Out-Host
            $best = $rows | Where-Object { $null -ne $_.ms } | Select-Object -First 1
            if (!$best) { throw 'No DNS provider answered.' }
            $text = "$($best.name) was fastest at $($best.ms) ms."
        }
        default { throw 'Unknown DNS action.' }
    }
    # Only makes the monitor look sooner. The change itself is done.
    try { Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) } catch {}
    Write-Status 'dns' @{text=$text; ok=$ok; mode=$Name}
}

function Read-DnsPreset {
    $catalog = Get-DnsCatalog
    $keys = Get-ListedDns
    for ($i=0; $i -lt $keys.Count; $i++) { Write-Host ("  [{0,2}] {1}" -f ($i+1),$catalog[$keys[$i]].name) }
    $n = Read-Choice 'Provider number (Enter to go back)'
    if ($n -match '^[0-9]{1,2}$' -and [int]$n -ge 1 -and [int]$n -le $keys.Count) { return $keys[[int]$n-1] }
}

function Show-DnsMenu {
    while ($true) {
        $physical = Get-PhysicalAdapter
        $lan = if ($physical) { @((Get-DnsClientServerAddress -InterfaceIndex $physical.Index -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses) } else { @() }
        Write-Host "`nDNS  |  now: $(Format-DnsState)" -ForegroundColor Cyan
        Write-Host '[1] NextDNS Premium, your own profile       - needs your profile ID'
        Write-Host "[2] My network's DNS ($(if ($lan.Count) { $lan -join ', ' } else { 'none found' }), from DHCP)  - outside the VPN"
        Write-Host '[3] Custom servers, optional DNS over HTTPS'
        Write-Host '[4] Obscura default (Mullvad DNS)  - removes custom DNS'
        Write-Host '[5] Control D Premium, your own profile     - needs your resolver ID'
        Write-Host '[6] No account needed: Cloudflare, Control D Free, NextDNS Free, DNS.SB, AdGuard DNS and Quad9'
        Write-Host '[7] Spread: each website sticks to one of several providers, so none of them sees everything'
        Write-Host '[8] Hide my IP address: Oblivious DNS through a relay, slower'
        Write-Host '[P] Pause or resume the DNS filter   [S] Speed test   [T] Test the DNS now in use'
        if ((Get-SavedNextDns) -or (Get-SavedDnsId 'controld')) { Write-Host '[F] Forget the saved NextDNS and Control D IDs on this PC' }
        $c = Read-Choice '[Enter] Back'
        try {
            switch ($c.ToUpperInvariant()) {
                { $_ -in '1','5' } {
                    $provider = if ($c -eq '1') { 'nextdns' } else { 'controld' }
                    $saved = Get-SavedDnsId $provider
                    $id = ''
                    $device = ''
                    if ($saved) {
                        $shown = $saved.Profile + $(if ($saved.Device) { ", device $($saved.Device -replace '--',' ')" } else { '' })
                        if ((Read-Choice "Saved ID: $shown.  [Enter] Use it   [N] Enter a different one") -eq '') { $id = $saved.Profile; $device = $saved.Device -replace '--',' ' }
                    }
                    if (!$id) {
                        $id = Read-Choice $(if ($c -eq '1') { 'NextDNS profile ID (6 characters, my.nextdns.io > Setup)' } else { 'Control D resolver ID (from the endpoint in your dashboard)' })
                        if (!$id) { continue }
                        $device = Read-Choice 'Device name for its logs (optional, Enter to skip)'
                    }
                    $choice = Resolve-DnsChoice @{provider=$provider; id=$id; device=$device}
                    Set-Dns $choice
                    Save-DnsId $choice
                    Test-CurrentDns
                }
                '2' {
                    Assert-DnsAllowed 'network'
                    $choice = Resolve-DnsChoice @{provider='network'}
                    Write-Host 'Lookups will go to your router outside the VPN. Your router''s DNS settings (e.g. NextDNS) apply,'
                    Write-Host 'and the DNS provider sees your home IP address, not the VPN exit.' -ForegroundColor Yellow
                    if ((Read-Choice 'Type YES to use it') -ne 'YES') { continue }
                    Set-Dns $choice
                    Test-CurrentDns
                }
                '3' {
                    $list = @((Read-Choice 'DNS server IP addresses, comma separated') -split '[,; ]+' | Where-Object { $_ })
                    Assert-DnsAllowed 'custom' $list
                    Save-CustomDns $list (Read-Choice 'DNS over HTTPS address, e.g. https://dns.quad9.net/dns-query (Enter for plain DNS)')
                    Set-Dns (Resolve-DnsChoice @{provider='custom'})
                    Test-CurrentDns
                }
                '4' { Remove-CustomDns; Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green; Test-CurrentDns }
                '6' { $key = Read-DnsPreset; if ($key) { Set-Dns (Resolve-DnsChoice @{provider=$key}); Test-CurrentDns } }
                '7' {
                    $keys = Get-ListedDns
                    for ($i=0; $i -lt $keys.Count; $i++) { Write-Host ("  [{0,2}] {1}" -f ($i+1),(Get-DnsCatalog)[$keys[$i]].name) }
                    Write-Host 'Pick providers with the same kind of filter. Otherwise a blocked site depends on which one it lands on.'
                    $n = @((Read-Choice "Numbers of 2 to 8 providers, comma separated (Enter for $(@(Get-SpreadIds @{}) -join ', '))") -split '[,; ]+' | Where-Object { $_ })
                    if (@($n | Where-Object { $_ -notmatch '^[0-9]{1,2}$' -or [int]$_ -lt 1 -or [int]$_ -gt $keys.Count }).Count) { throw 'Enter numbers from the list.' }
                    $choice = Resolve-DnsChoice @{provider='spread'; providers=(@($n | ForEach-Object { $keys[[int]$_-1] }) -join ',')}
                    Set-Dns $choice; Save-DnsId $choice; Test-CurrentDns
                }
                '8' { Set-Dns (Resolve-DnsChoice @{provider='oblivious'}); Test-CurrentDns }
                'P' { if ((Get-DnsInfo).health -eq 'paused') { Resume-DnsFilter } else { Suspend-DnsFilter 5 } }
                'S' { Invoke-DnsSpeedTest | Format-Table @{n='Provider';e={$_.name}},@{n='Lookup, ms';e={$_.ms}},@{n='Failed';e={$_.failed}} -AutoSize | Out-Host }
                'T' { Test-CurrentDns }
                'F' { Remove-ItemProperty -LiteralPath $SettingsKey -Name NextDnsProfile,NextDnsDevice,ControlDResolver,ControlDDevice -ErrorAction SilentlyContinue; Write-Host 'Saved IDs forgotten. Active DNS is unchanged.' -ForegroundColor Green }
                '' { return }
            }
            Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
        } catch { Write-Warning $_.Exception.Message }
    }
}

