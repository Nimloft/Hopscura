# Tests Hopscura on this PC with the installed helper and the real VPN. Run it from your own PowerShell before a release:
#   .\tests\live.ps1                    everything, about 35 minutes
#   .\tests\live.ps1 -Only Open,Port    some parts
# Stay for the first two minutes: Windows asks for permission to stop Obscura's service, for the Service part.
# It connects and disconnects many times. Close Hopscura first for the App and Rename parts. The Deck and Rename parts run the plugin with
# the Node.js of Stream Deck, or your own, and a stand-in for Stream Deck, so your own keys are not touched. Your exit, entry server rules, DNS, key setting, kill switch and
# Obscura settings are put back at the end, also after Ctrl+C. The timeline, route history and benchmarks keep the test's entries.
param([ValidateSet('Service','Hosts','Kinds','City','Entry','Keys','Lan','Port','Open','Routes','Dns','Settings','Kill','Rules','App','Deck','Rename')][string[]]$Only)
$ErrorActionPreference='Stop'
[Net.ServicePointManager]::SecurityProtocol='Tls12'
$data=Join-Path $env:LOCALAPPDATA 'Hopscura'; $user='HKCU:\Software\Hopscura'; $machine='HKLM:\SOFTWARE\Hopscura'
$root=Split-Path $PSScriptRoot; $script:failed=0; $script:passed=0
function Now { [DateTimeOffset]::Now.ToUnixTimeMilliseconds() }
function Read-Data($Name) { foreach ($i in 1..20) { try { return ([IO.File]::ReadAllText("$data\$Name") | ConvertFrom-Json) } catch { Start-Sleep -Milliseconds 100 } } }
function Check($Name,$Ok,$Detail='') {
    if ($Ok) { $script:passed++ } else { $script:failed++ }
    Write-Host ("{0:HH:mm:ss} {1} {2}  [{3}]" -f (Get-Date),$(if ($Ok) {'PASS'} else {'FAIL'}),$Name,$Detail) -ForegroundColor $(if ($Ok) {'Gray'} else {'Red'})
}
function Start-Job1($Request) {
    foreach ($i in 1..240) { $run=Read-Data 'run.json'; if ($run.done -or (Now)-$run.time -gt 1200000) { break }; Start-Sleep -Milliseconds 500 }
    Start-Sleep -Milliseconds 300
    $Request.origin='desktop'; $script:asked=Now
    [IO.File]::WriteAllText("$data\request.json",(ConvertTo-Json $Request -Compress))
    $null=schtasks /Run /TN Hopscura
}
function Wait-Job1([int]$Seconds=200,[scriptblock]$While) {
    while ((Now)-$asked -lt $Seconds*1000) {
        Start-Sleep -Milliseconds 200; if ($While) { & $While }
        $run=Read-Data 'run.json'
        if ($run.time -ge $asked-500 -and $run.done -and !(Test-Path "$data\request.json")) { $s=Read-Data 'status.json'; $s | Add-Member took ([math]::Round(((Now)-$asked)/1000,1)); return $s }
    }
    [pscustomobject]@{stage='timeout'; text="nothing after $Seconds s"; took=$Seconds}
}
function Send($Request) { Start-Job1 $Request; Wait-Job1 }
# What the monitor reports, once it is newer than this call.
function Get-Live($Want='connected',[scriptblock]$Until={$true},[int]$Seconds=25) {
    $from=Now
    do { [IO.File]::WriteAllText("$data\heartbeat",[string](Now)); Start-Sleep -Milliseconds 400; $s=Read-Data 'state.json' } while ((Now)-$from -lt $Seconds*1000 -and !($s.time -gt $from -and $s.state -eq $Want -and (& $Until)))
    $s
}
function Get-Policy { [string](Get-ItemProperty $machine).RelayPolicy }
function Get-KeyTime { [long](Get-ItemProperty $machine).KeyChanged }
function Get-LanRoutes { @(Get-NetRoute -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object RouteMetric -EQ 4711) }
# The country a site sees, over a new connection each time.
function Get-Country { $t=& curl.exe -s -m 6 https://www.cloudflare.com/cdn-cgi/trace | Out-String; if ($t -match 'loc=(\w+)') { $Matches[1] } else { 'none' } }
function Open-Line { $c=[Net.Sockets.TcpClient]::new('www.cloudflare.com',443); $c.ReceiveTimeout=6000; $s=[Net.Security.SslStream]::new($c.GetStream()); $s.AuthenticateAsClient('www.cloudflare.com'); $s }
function Read-Line1($Line) {
    try {
        $ask=[Text.Encoding]::ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1`r`nHost: www.cloudflare.com`r`nConnection: keep-alive`r`n`r`n"); $Line.Write($ask,0,$ask.Length)
        $buffer=[byte[]]::new(8192); $text=''
        do { $n=$Line.Read($buffer,0,8192); $text+=[Text.Encoding]::ASCII.GetString($buffer,0,$n) } while ($n -and $text -notmatch 'loc=\w+')
        if ($text -match 'loc=(\w+)') { $Matches[1] } else { 'closed' }
    } catch { 'closed' }
}
function Say($s) { "$($s.stage) $($s.server) $($s.text) $($s.took) s" }
function Part($Name,[scriptblock]$Body) {
    if ($Only -and $Name -notin $Only) { return }
    Write-Host "`n$Name" -ForegroundColor Cyan
    try { . $Body } catch { Check "$Name did not finish" $false "$($_.Exception.Message) line $($_.InvocationInfo.ScriptLineNumber)" }
}
$any=@{action='connect'; where='International'; privacyMode=$true}
# The real app, and its buttons by name.
function Open-App {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $script:ui=[Windows.Automation.AutomationElement]; $script:window=$null; $script:app=Start-Process "$root\Hopscura.exe" -PassThru
    foreach ($i in 1..40) { Start-Sleep -Milliseconds 500; $app.Refresh(); if ($app.MainWindowHandle -ne 0) { $script:window=$ui::FromHandle($app.MainWindowHandle); break } }
    Start-Sleep 3
}
function Close-App { if ($app -and !$app.HasExited) { $null=$app.CloseMainWindow(); if (!$app.WaitForExit(4000)) { $app.Kill() } } }
function Find($Name) { $window.FindFirst('Descendants',[Windows.Automation.PropertyCondition]::new($ui::NameProperty,$Name)) }
function Click($Name) { foreach ($i in 1..30) { $b=Find $Name; if ($b -and $b.Current.IsEnabled -and !$b.Current.IsOffscreen) { break }; Start-Sleep -Milliseconds 300 }; $script:asked=Now; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Write-Field($Name,$Text) {
    $box=[Windows.Automation.AndCondition]::new([Windows.Automation.PropertyCondition]::new($ui::NameProperty,$Name),[Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[Windows.Automation.ControlType]::Edit))
    foreach ($i in 1..30) { $b=$window.FindFirst('Descendants',$box); if ($b) { break }; Start-Sleep -Milliseconds 300 }
    $b.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}
# The real plugin, with a stand-in for Stream Deck (tests/live-deck.js).
$node=@(Get-ChildItem "$env:APPDATA\Elgato\StreamDeck\NodeJS\20*\node.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1).FullName
if (!$node) { $node=[string](Get-Command node -ErrorAction SilentlyContinue).Source }
function Open-Deck {
    $script:deck=[Diagnostics.Process]::Start([Diagnostics.ProcessStartInfo]@{FileName=$node;Arguments="`"$PSScriptRoot\live-deck.js`"";UseShellExecute=$false;RedirectStandardInput=$true;RedirectStandardOutput=$true})
    $r=Read-Deck; if (!$r.ok) { throw "The plugin did not start: $($r.value)" }
}
function Read-Deck { $line=$deck.StandardOutput.ReadLine(); if (!$line) { throw 'The plugin stopped' }; $line | ConvertFrom-Json }
function Use-Deck($Do,$Id,$More=@{}) { $deck.StandardInput.WriteLine((ConvertTo-Json (@{do=$Do;id=$Id}+$More) -Depth 5 -Compress)); $deck.StandardInput.Flush(); Read-Deck }
# A press that starts a job. "Hold" as long as a person would.
function Press-Deck($Id,$Hold=30) { $script:asked=Now; $null=Use-Deck 'press' $Id @{hold=$Hold}; Wait-Job1 }
function Close-Deck { if ($deck -and !$deck.HasExited) { try { $deck.StandardInput.Close() } catch {}; if (!$deck.WaitForExit(9000)) { $deck.Kill() } } }

foreach ($name in 'Hopscura.cmd','run.ps1','DnsRelay.cs') {
    if ((Get-FileHash "$env:ProgramData\Hopscura\$name").Hash -ne (Get-FileHash "$root\com.nimloft.obscura.sdPlugin\elevated\$name").Hash) { throw "The installed helper is not this version. Open Hopscura and update it first." }
}
if ((!$Only -or 'App' -in $Only -or 'Rename' -in $Only) -and (Get-Process Hopscura -ErrorAction SilentlyContinue)) { throw 'Close Hopscura first, also in the tray. Or leave out the App and Rename parts with -Only.' }
if ((!$Only -or 'Deck' -in $Only -or 'Rename' -in $Only) -and !$node) { throw 'The Deck and Rename parts need Stream Deck or Node.js 20 on this PC. Leave them out with -Only.' }
$build=[Environment]::OSVersion.Version.Build; Write-Host "Windows $(if ($build -ge 22000) { 11 } else { 10 }) build $build, PowerShell $($PSVersionTable.PSVersion), plugin on $(if ($node) { & $node --version } else { 'no Node.js' })"
$first=Get-Live 'connected' {$true} 8
$saved=@{}; foreach ($name in 'KeyChange','AppProfiles','Schedules','RotateHours','DnsSpread','EntryWarning','Networks','Renamed','LastProfile') { $saved[$name]=(Get-ItemProperty $user).$name }
$rules=Get-Policy | ConvertFrom-Json; $kill=try { (Get-ItemProperty $machine).KillSwitch | ConvertFrom-Json } catch {}
if ($kill.on) { $null=Send @{action='killswitch';mode='off'} }
Set-ItemProperty $user RotateHours 0
$exits=(Read-Data 'catalog\exits.json').exits; $relays=Read-Data 'catalog\relays.json'
if (!(Test-Path "$user\Profiles")) { $null=New-Item "$user\Profiles" }
$own=$rules; if ($own.strict -or $own.split) { $rules=[pscustomobject]@{only=''; exclude=''} }
# With separate countries, the saved list also holds the exit country. The base lists are the user's own.
$relay=if ($rules.split) { @{only=[string]$rules.baseOnly; exclude=[string]$rules.baseExclude} } else { @{only=[string]$rules.only; exclude=[string]$rules.exclude} }
$allowed=@($relays | Where-Object { (!$relay.only -or $_.country_code -in $relay.only.Split(',')) -and $_.country_code -notin $relay.exclude.Split(',') })
function Get-Kept($Relay) { @{relayCountries=[string]$Relay.only; excludeRelays=[string]$Relay.exclude} }
$keep=Get-Kept $relay
# Strict mode and separate countries outlast an ordinary change of filter, so clear everything before putting the rules back.
function Reset-Rules($Connect) {
    $null=Send ($Connect+@{clearRelayFilter=$true})
    if ($relay.only -or $relay.exclude -or $rules.relay -or $rules.split -or $rules.strict) { $null=Send ($Connect+$keep+@{entryServer=[string]$rules.relay; separateCountries=[bool]$rules.split; strictCountries=[bool]$rules.strict}) }
}
# Without what follows from the exit in use: with separate countries, the list also holds that exit's country.
function Get-OwnRules($Rules) { "only=$(if ($Rules.split) { $Rules.baseOnly } else { $Rules.only }) exclude=$(if ($Rules.split) { $Rules.baseExclude } else { $Rules.exclude }) relay=$($Rules.relay) split=$([bool]$Rules.split) strict=$([bool]$Rules.strict)" }
function Get-RuleText($Rules) { ('only','exclude','relay','split','strict','exitCountry' | ForEach-Object { "$_=$($Rules.$_)" }) -join ' ' }

try {
    $null=Send @{action='disconnect'}; $null=Get-Live 'disconnected'; $home1=Get-Country
    Check 'start: outside the VPN' ($home1 -ne 'none') $home1
    # The parts below choose countries that your own strict mode would refuse, so they do without it, also after a reset. The end puts it back.
    if ($own.strict -or $own.split) { $null=Send ($any+@{clearRelayFilter=$true}); $null=Send @{action='disconnect'}; $now=Get-Policy | ConvertFrom-Json; Check 'your own strict rules are off for the test' (!$now.strict -and !$now.split) (Get-Policy) }
    # A country with several servers in one city, away from home.
    $city=$exits | Where-Object { $_.country_code -ne $home1 } | Group-Object { "$($_.country_code) $($_.city_code)" } | Where-Object Count -GE 4 | Sort-Object { $_.Name -notmatch '^(nl|de|se) ' } | Select-Object -First 1
    $land=$city.Name.Split(' ')[0].ToUpper()

    Part 'Open' {
        # A connection opened before the VPN must not carry on outside it.
        $line=Open-Line; $was=Read-Line1 $line
        $r=Send $any; $now=Read-Line1 $line
        Check 'open connection does not stay outside' ($was -eq $home1 -and $now -ne $home1) "before $was, after $now, new $(Get-Country), $(Say $r)"
        $line=Open-Line; $r=Send @{action='obscura';name='reconnect'}; Check 'reconnect' ($r.stage -eq 'connected' -and (Get-Country) -ne $home1) (Say $r)
    }
    Part 'Service' {
        # Obscura's service stops, as when it hangs while Windows starts. The kill switch must hold, disconnecting must end it, and connecting must start the service.
        $service={ [string](Get-Service 'Obscura VPN Service').Status }
        $null=Send $any; $null=Send @{action='killswitch';mode='on';lan=$true}; $null=Get-Live 'connected' { $s.killSwitch -eq 'on' }
        try { Start-Process "$env:SystemRoot\System32\sc.exe" -ArgumentList 'stop "Obscura VPN Service"' -Verb RunAs -WindowStyle Hidden -Wait } catch {}
        foreach ($i in 1..40) { if ((& $service) -eq 'Stopped') { break }; Start-Sleep -Milliseconds 500 }
        if ((& $service) -ne 'Stopped') { Check 'service stopped for the test' $false 'Windows was not given permission, or the service would not stop' }
        else {
            $s=Get-Live 'unknown' { $s.service -eq 'stopped' } 45; Check 'says that the service stopped' ($s.service -eq 'stopped') $s.text
            $seen=Get-Country; Check 'kill switch holds without the service' ($seen -eq 'none') "seen from $seen"
            $r=Send @{action='disconnect'}; $seen=Get-Country; Check 'disconnecting gives the internet back' ($r.stage -eq 'disconnected' -and $seen -eq $home1) "$(Say $r) seen from $seen"
            Check 'and leaves the service stopped' ((& $service) -eq 'Stopped') (& $service)
            $r=Send $any; Check 'connecting starts the service' ($r.stage -eq 'connected' -and (& $service) -eq 'Running' -and (Get-Country) -notin $home1,'none') (Say $r)
        }
        $null=Send @{action='killswitch';mode='off'}; $null=Get-Live 'connected' { $s.killSwitch -eq 'off' }
    }
    Part 'Hosts' {
        # DataPacket in detail, then every company.
        $by=@{}; foreach ($m in (Read-Data 'catalog\mullvad.json').wireguard.relays) { if ($m.active) { $by[[string]$m.hostname]=[string]$m.provider } }
        $avoid='DataPacket'; $away=@($exits | Where-Object { $_.country_code -ne $home1 -and $by[[string]$_.provider_id] })
        # A city with exits at DataPacket and at least three elsewhere, so that avoiding makes a difference.
        $mixed=$away | Group-Object { "$($_.country_code) $($_.city_code)" } | Where-Object { @($_.Group | Where-Object { $by[[string]$_.provider_id] -eq $avoid }).Count -and @($_.Group | Where-Object { $by[[string]$_.provider_id] -ne $avoid }).Count -ge 3 } | Select-Object -First 1
        if ($mixed) {
            $r=Send ($any+@{countries=$mixed.Name.Split(' ')[0].ToUpper();excludeHosts=$avoid}); $s=Get-Live 'connected' { $s.exitHost }
            Check "avoids $avoid" ($r.stage -eq 'connected' -and $by[[string]$s.server] -and $by[[string]$s.server] -ne $avoid) "$(Say $r) at $($by[[string]$s.server])"
            Check 'names the company behind the exit' ($s.exitHost -eq $by[[string]$s.server]) "exit $($s.exitHost), entry $(if ($s.relayHost) { $s.relayHost } else { 'unknown' })"
            $fine=($mixed.Group | Where-Object { $by[[string]$_.provider_id] -ne $avoid })[0].id; $null=Send @{action='connectExit';exit=$fine;excludeHosts=$avoid}
            foreach ($n in 1..2) { $r=Send ($any+@{sameCity=$true}); $s=Get-Live; Check 'still avoided within the city' ($r.stage -eq 'connected' -and $by[[string]$s.server] -and $by[[string]$s.server] -ne $avoid) "$(Say $r) at $($by[[string]$s.server])" }
            $was=(Get-Live).server; $bad=($mixed.Group | Where-Object { $by[[string]$_.provider_id] -eq $avoid })[0].id
            $r=Send @{action='connectExit';exit=$bad;excludeHosts=$avoid}; Check "an exit at $avoid is refused" ($r.stage -eq 'error' -and $r.text -match $avoid -and (Get-Live).server -eq $was) (Say $r)
        }
        Check 'found a city to test' ([bool]$mixed) $mixed.Name
        # Every company in turn: avoided where it has most exits, the only one left, and in each country that has no other.
        $everyone=@($away | ForEach-Object { $by[[string]$_.provider_id] } | Sort-Object -Unique)
        foreach ($p in $everyone) {
            $lands=@($away | Group-Object country_code | ForEach-Object { [pscustomobject]@{code=$_.Name.ToUpper(); share=@($_.Group | Where-Object { $by[[string]$_.provider_id] -eq $p }).Count/$_.Count} } | Where-Object share -GT 0 | Sort-Object share -Descending)
            $most=$lands | Where-Object share -LT 1 | Select-Object -First 1
            if ($most) {
                $r=Send ($any+@{countries=$most.code;excludeHosts=$p}); $s=Get-Live; $at=$by[[string]$s.server]
                Check "$p avoided in $($most.code)" ($r.stage -eq 'connected' -and $s.country -eq $most.code -and $at -and $at -ne $p) "$(Say $r) at $at, $p has $([math]::Round(100*$most.share))% there"
            }
            $r=Send ($any+@{excludeHosts=(@($everyone | Where-Object { $_ -ne $p }) -join ',')}); $s=Get-Live; $at=$by[[string]$s.server]
            Check "all avoided except $p" ($r.stage -eq 'connected' -and $at -eq $p) "$(Say $r) at $at"
            $was=$s.server; $bad=@($away | Where-Object { $by[[string]$_.provider_id] -eq $p -and $_.provider_id -ne $was })[0]
            if ($bad) { $r=Send @{action='connectExit';exit=$bad.id;excludeHosts=$p}; Check "an exit at $p is refused" ($r.stage -eq 'error' -and $r.text -match [regex]::Escape($p) -and (Get-Live).server -eq $was) (Say $r) }
            foreach ($land1 in @($lands | Where-Object share -EQ 1)) {
                $r=Send ($any+@{countries=$land1.code;excludeHosts=$p}); $s=Get-Live
                Check "$($land1.code) only has $p, still connected" ($r.stage -eq 'error' -and $r.text -match [regex]::Escape($p) -and $s.server -eq $was) (Say $r)
            }
        }
        Reset-Rules $any
    }
    Part 'Kinds' {
        # Only servers Mullvad owns: chosen, kept within the city and with a new entry server, and refused when there is none.
        $is=@{}; foreach ($m in (Read-Data 'catalog\mullvad.json').wireguard.relays) { if ($m.active) { $is[[string]$m.hostname]=$m } }
        $away=@($exits | Where-Object { $_.country_code -ne $home1 -and $is[[string]$_.provider_id] })
        $own=@{ownedOnly=$true}
        $r=Send ($any+$own); $s=Get-Live 'connected' { $null -ne $s.exitOwned }
        Check 'only owned servers' ($r.stage -eq 'connected' -and $is[[string]$s.server].owned -eq $true) (Say $r)
        Check 'says who owns the exit, and that it runs from RAM' ($s.exitOwned -eq [bool]$is[[string]$s.server].owned -and $s.exitRam -eq [bool]$is[[string]$s.server].stboot) "owned $($s.exitOwned), RAM $($s.exitRam)"
        # A city with owned and rented servers, so that keeping to the owned ones makes a difference.
        $mixed=$away | Group-Object { "$($_.country_code) $($_.city_code)" } | Where-Object { @($_.Group | Where-Object { $is[[string]$_.provider_id].owned }).Count -ge 3 -and @($_.Group | Where-Object { !$is[[string]$_.provider_id].owned }).Count } | Select-Object -First 1
        Check 'found a city with both' ([bool]$mixed) $mixed.Name
        if ($mixed) {
            $null=Send (@{action='connectExit';exit=@($mixed.Group | Where-Object { $is[[string]$_.provider_id].owned })[0].id}+$own); $null=Get-Live
            foreach ($n in 1..2) { $r=Send ($any+@{sameCity=$true}); $s=Get-Live; Check 'still owned within the city' ($r.stage -eq 'connected' -and $is[[string]$s.server].owned -eq $true) (Say $r) }
            $was=$s.server; $r=Send @{action='entry'}; $null=Get-Live; $r=Send ($any+@{sameCity=$true}); $s=Get-Live
            Check 'and after a new entry server' ($r.stage -eq 'connected' -and $s.server -ne $was -and $is[[string]$s.server].owned -eq $true) (Say $r)
            $was=$s.server; $rented=@($mixed.Group | Where-Object { !$is[[string]$_.provider_id].owned })[0].id
            $r=Send (@{action='connectExit';exit=$rented}+$own); Check 'a rented exit is refused' ($r.stage -eq 'error' -and $r.text -match 'does not own' -and (Get-Live).server -eq $was) (Say $r)
        }
        $none=$away | Group-Object country_code | Where-Object { !@($_.Group | Where-Object { $is[[string]$_.provider_id].owned }).Count } | Select-Object -First 1
        if ($none) { $was=(Get-Live).server; $r=Send ($any+$own+@{countries=$none.Name.ToUpper()}); Check "$($none.Name) has no owned servers, still connected" ($r.stage -eq 'error' -and $r.text -match 'only servers Mullvad owns' -and (Get-Live).server -eq $was) (Say $r) }
    }
    $null=Send ($any+@{countries=$land}); $null=Get-Live
    Part 'City' {
        # In a city with at least four, so that none has to be used twice.
        $null=Send @{action='connectExit';exit=$city.Group[0].id}; $seen=@((Get-Live).server); foreach ($n in 1..3) { $r=Send ($any+@{sameCity=$true}); $s=Get-Live; Check "another server in $($s.city)" ($r.stage -eq 'connected' -and $s.country -eq $land -and $s.server -notin $seen) (Say $r); $seen+=$s.server }
        # A place with few servers, all used: it must go round, not between two.
        $few=$exits | Where-Object { $_.country_code -ne $home1 } | Group-Object { "$($_.country_code) $($_.city_code)" } | Where-Object Count -EQ 3 | Select-Object -First 1
        if ($few) {
            $null=Send @{action='connectExit';exit=$few.Group[0].id}; $order=@((Get-Live).server); foreach ($n in 1..5) { $null=Send ($any+@{sameCity=$true}); $order+=(Get-Live).server }
            Check "three servers in turn, $($few.Name)" (@($order[0..2] | Sort-Object -Unique).Count -eq 3 -and @($order[3..5] | Sort-Object -Unique).Count -eq 3) ($order -join ' ')
        }
        $one=$exits | Where-Object { $_.country_code -ne $home1 } | Group-Object { "$($_.country_code) $($_.city_code)" } | Where-Object Count -EQ 1 | Select-Object -First 1
        if ($one) { $null=Send @{action='connectExit';exit=$one.Group[0].id}; $r=Send ($any+@{sameCity=$true}); Check 'a city with one server' ($r.stage -eq 'error' -and (Get-Live).exit -eq $one.Group[0].id) (Say $r) }
    }
    Part 'Entry' {
        $pin=$allowed[0].id; $r=Send ($any+$keep+@{entryServer=$pin}); $s=Get-Live
        Check "only entry server $pin" ($r.stage -eq 'connected' -and $s.relay -eq $pin -and $s.route -eq 'Match') "$(Say $r) relay $($s.relay)"
        $r=Send ($any+@{sameCity=$true}); $s=Get-Live; Check 'kept by a switch within the city' ($r.stage -eq 'connected' -and $s.relay -eq $pin) "$(Say $r) relay $($s.relay)"
        # The last one exists, in a country the same request avoids.
        $out=$relays | Where-Object country_code -NE $allowed[0].country_code | Select-Object -First 1
        foreach ($bad in 'ZZZ-999','A;calc',$out.id) { $was=(Get-Live).server; $r=Send ($any+@{entryServer=$bad;relayCountries='';excludeRelays=$(if ($bad -eq $out.id) { $out.country_code.ToUpper() } else { '' })}); $s=Get-Live; Check "$bad refused, still connected" ($r.stage -eq 'error' -and $s.server -eq $was -and $s.relay -eq $pin) (Say $r) }
        # The same exit again, after avoiding the country of the first hop in use.
        $exit=(Get-Live).exit; $from=($relays | Where-Object id -EQ $pin).country_code.ToUpper()
        $r=Send @{action='connectExit';exit=$exit;excludeRelays=$from}; $s=Get-Live; Check "same exit, now avoiding $from" ($r.stage -eq 'connected' -and $s.exit -eq $exit -and $s.relayCountry -ne $from) "$(Say $r) relay $($s.relay)"
        Reset-Rules $any; Check 'chosen server cleared' ((Get-Policy) -notmatch '"relay"') (Get-Policy)
    }
    Part 'Keys' {
        Set-ItemProperty $user KeyChange '"connect"'; $k=Get-KeyTime; $r=Send $any; Check 'new key on connecting' ((Get-KeyTime) -gt $k) (Say $r)
        $k=Get-KeyTime; $r=Send @{action='obscura';name='reconnect'}; Check 'new key on reconnecting' ((Get-KeyTime) -gt $k) (Say $r)
        $keys=@{}; Start-Job1 ($any+@{method='compare'}); $r=Wait-Job1 240 { $keys[(Get-KeyTime)]=1 }; Check 'one key for a comparison' ($r.stage -eq 'connected' -and $keys.Count -eq 2) "$(Say $r) $($keys.Count-1) new"
        Set-ItemProperty $user KeyChange '"daily"'; $k=Get-KeyTime; $r=Send $any; Check 'not twice in a day' ((Get-KeyTime) -eq $k) (Say $r)
    }
    Part 'Lan' {
        $r=Send @{action='obscura';name='lan';on=$true}; $way=(Get-LanRoutes | Select-Object -First 1).NextHop
        Check 'local networks on' ((Get-LanRoutes).Count -eq 3 -and (Get-Country) -ne $home1) "$(Say $r) through $way"
        Check 'the tunnel keeps its own address' ((Find-NetRoute -RemoteIPAddress 10.64.0.1)[1].NextHop -ne $way) ''
        $r=Send @{action='disconnect'}; Check 'gone after disconnecting' (!(Get-LanRoutes).Count) (Say $r)
        $r=Send $any; Check 'back after connecting' ((Get-LanRoutes).Count -eq 3) (Say $r)
        $r=Send @{action='obscura';name='lan';on=$false}; Check 'local networks off' (!(Get-LanRoutes).Count) (Say $r)
    }
    Part 'Port' {
        foreach ($n in 1..3) { $r=Send @{action='obscura';name='reconnect'}; $from=Now; $s=Get-Live 'connected' { $s.port } 20; $late=[math]::Round(((Now)-$from)/1000,1); Check 'port shown soon after connecting' ($s.port -in 53,443,50000 -and $late -lt 10) "$($s.relay) port $($s.port) after $late s" }
    }
    Part 'Routes' {
        $was=(Get-Live).server; $r=Send ($any+@{newExit=$true}); $s=Get-Live; Check 'a new exit' ($r.stage -eq 'connected' -and $s.server -ne $was) (Say $r)
        $r=Send ($any+@{bothHops='Abroad';separateCountries=$true;strictCountries=$true}); $s=Get-Live; Check 'both hops abroad, separate and strict' ($s.route -eq 'Match' -and $s.relayCountry -ne $s.country -and $home1 -notin $s.relayCountry,$s.country) "$($s.relayCountry) to $($s.country)"
        $r=Send ($any+@{countries='D1'}); Check 'a bad country is refused' ($r.stage -eq 'error') (Say $r)
        Reset-Rules $any; Check 'strict mode ends with a reset' ((Get-OwnRules (Get-Policy | ConvertFrom-Json)) -eq (Get-OwnRules $rules)) (Get-Policy)
        $was=(Get-Live).server; $script:told=$false; Start-Job1 ($any+@{method='compare'}); $r=Wait-Job1 120 { if (!$script:told -and (Now)-$asked -gt 9000) { [IO.File]::WriteAllText("$data\cancel",''); $script:told=$true } }; Check 'a cancelled comparison goes back' ($r.stage -eq 'cancelled' -and (Get-Live).server -eq $was) (Say $r)
        $r=Send @{action='speed'}; Check 'speed test' ($r.stage -eq 'speed' -and $r.down) (Say $r)
        $r=Send @{action='privacy'}; Check 'privacy check' ($r.stage -eq 'leak' -and $r.mullvad -and $r.dnsOk) "IPv6 $($r.ipv6)"
        foreach ($mode in 'inspect','refresh') { $r=Send @{action='firewall';mode=$mode}; Check "firewall $mode" ($r.stage -eq 'firewall') (Say $r) }
    }
    Part 'Dns' {
        foreach ($id in 'quad9','adguard','controld','nextdns-free','controld-p2','dnssb','cloudflare-security') { $r=Send @{action='dns';mode='set';provider=$id}; Clear-DnsClientCache; Check "DNS $id" ($r.stage -eq 'dns' -and (Resolve-DnsName example.com -ErrorAction SilentlyContinue) -and (Get-Live 'connected' { $s.dns.provider -eq $id }).dns.provider -eq $id) (Say $r) }
        # Hopscura's own DNS service: spreading, and Oblivious DNS.
        foreach ($set in @{provider='spread';providers='dnssb,cloudflare,controld-p0,nextdns-free,adguard-unfiltered'},@{provider='oblivious'}) {
            $id=$set.provider; $r=Send (@{action='dns';mode='set'}+$set); Clear-DnsClientCache; $s=Get-Live 'connected' { $s.dns.provider -eq $id }
            $clock=[Diagnostics.Stopwatch]::StartNew(); $found=@('example.com','wikipedia.org','github.com','debian.org' | Where-Object { Resolve-DnsName $_ -Type A -DnsOnly -ErrorAction SilentlyContinue }).Count; $ms=[int]($clock.ElapsedMilliseconds/4)
            Check "DNS $id" ($r.stage -eq 'dns' -and $r.ok -and $found -eq 4 -and $s.dns.provider -eq $id -and $s.dns.encrypted) "$(Say $r) $found of 4 found, $ms ms each"
            if ($id -in 'spread','oblivious') {
                $big=@(Resolve-DnsName google.com -Type TXT -DnsOnly -ErrorAction SilentlyContinue).Count; Check "$id, a long answer" ($big -gt 3) "$big records"
                $r=Send @{action='privacy'}; Check "$id, privacy check" ($r.dnsOk -and $r.mullvad) "$($r.dns -join ', ')"
                $r=Send @{action='obscura';name='reconnect'}; Clear-DnsClientCache; $on=Get-Live 'connected' { $s.dns.health -in 'ok','checking' -and $s.dns.servers -eq '127.0.0.54' }; Check "$id, back after a reconnect" ($on.dns.servers -eq '127.0.0.54' -and (Resolve-DnsName example.org -DnsOnly -ErrorAction SilentlyContinue)) (Say $r)
            }
        }
        $null=Send @{action='killswitch';mode='on';lan=$true}; Clear-DnsClientCache; Check 'oblivious, with the kill switch' ([bool](Resolve-DnsName example.net -DnsOnly -ErrorAction SilentlyContinue)) ''; $null=Send @{action='killswitch';mode='off'}
        $r=Send @{action='dns';mode='set';provider='spread';providers='dnssb'}; Check 'one provider to spread over refused' ($r.stage -eq 'error') (Say $r)
        $null=Send @{action='dns';mode='pause';minutes=5}; Check 'paused' ((Get-Live 'connected' { $s.dns.health -eq 'paused' }).dns.health -eq 'paused') ''
        $null=Send @{action='dns';mode='resume'}; Check 'resumed' ((Get-Live 'connected' { $s.dns.health -ne 'paused' }).dns.health -ne 'paused') ''
        $r=Send @{action='dns';mode='speed'}; Check 'DNS speed test' ($r.stage -eq 'dns') (Say $r)
        $r=Send @{action='dns';mode='set';provider='nobody'}; Check 'unknown provider refused' ($r.stage -eq 'error') (Say $r)
    }
    Part 'Settings' {
        foreach ($name in 'tcp','padding','smallMtu','quantum','autoConnect') {
            $was=[bool]$first.obscura.$name; $null=Send @{action='obscura';name=$name;on=(!$was)}; $a=Get-Live 'connected' { [bool]$s.obscura.$name -ne $was }; $extra=''
            if ($name -eq 'tcp' -and !$was) { $null=Send @{action='obscura';name='reconnect'}; $extra=(Get-Live 'connected' { $s.transport -like 'tcp*' }).transport }
            $null=Send @{action='obscura';name=$name;on=$was}; $b=Get-Live 'connected' { [bool]$s.obscura.$name -eq $was }
            Check "$name changes and goes back" ([bool]$a.obscura.$name -ne $was -and [bool]$b.obscura.$name -eq $was) $extra
        }
        $null=Send @{action='obscura';name='reconnect'}
    }
    Part 'Kill' {
        $r=Send @{action='killswitch';mode='on';lan=$true}; Check 'on' ((Get-Live 'connected' { $s.killSwitch -eq 'on' }).killSwitch -eq 'on') (Say $r)
        $seen=@{}; Start-Job1 ($any+@{newExit=$true}); $r=Wait-Job1 90 { $seen[(Get-Country)]=1 }; Check 'nothing leaves from home while switching' ($r.stage -eq 'connected' -and !$seen[$home1]) "seen from $($seen.Keys -join ', ')"
        $r=Send @{action='disconnect'}; $null=Get-Live 'disconnected'; Check 'disconnecting gives the internet back' ((Get-Country) -eq $home1) (Say $r)
        $r=Send $any; Check 'returns with the next connection' ((Get-Live 'connected' { $s.killSwitch -eq 'on' }).killSwitch -eq 'on') (Say $r)
        $r=Send @{action='killswitch';mode='off'}; Check 'off' ((Get-Live 'connected' { $s.killSwitch -eq 'off' }).killSwitch -eq 'off') (Say $r)
    }
    # A profile for the rules, the app and the keys: exits in one country, with today's first-hop rules.
    Set-ItemProperty "$user\Profiles" 'live-test' (ConvertTo-Json @{where='International';countries=$land;exclude='';relay=$relay;privacy=$true;test=$false} -Compress)
    $other=@{countries=($exits | Where-Object { $_.country_code -notin $home1,$land } | Group-Object country_code | Sort-Object Count -Descending | Select-Object -First 1).Name.ToUpper()}
    function Wait-Event($Why,$From,$Seconds) { while ((Now)-$From -lt $Seconds*1000) { [IO.File]::WriteAllText("$data\heartbeat",[string](Now)); Start-Sleep -Milliseconds 400; $e=Get-Content "$data\events.ndjson" -Tail 4 | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object { $_.t -gt $From -and $_.why -eq $Why }; if ($e) { return $true } } }
    Part 'Rules' {
        $null=Send ($any+$other); Start-Sleep 11
        $copy=Join-Path $env:TEMP 'hopscura-live.exe'; Copy-Item "$env:windir\System32\PING.EXE" $copy -Force; $from=Now
        Set-ItemProperty $user AppProfiles '[{"app":"hopscura-live.exe","profile":"live-test","auto":true}]'; Start-Sleep 6
        $program=Start-Process $copy -ArgumentList '-t','127.0.0.1' -WindowStyle Hidden -PassThru
        try { Check 'a program opens' ((Wait-Event 'program' $from 70) -and (Get-Live).country -eq $land) (Get-Live).autoNote } finally { $from=Now; $program.Kill() }
        # Back to the profile chosen last, which can test exits first. A busy connection also makes it wait, for at most two minutes.
        Check 'and closes' (Wait-Event 'programend' $from 240) (Get-Live).autoNote
        Remove-ItemProperty $user AppProfiles; $program.WaitForExit(); Remove-Item $copy
        # That profile may have brought strict mode back.
        $r=Send ($any+$other+@{clearRelayFilter=$true}); Check 'away again' ($r.stage -eq 'connected') (Say $r); $at=(Get-Date).AddMinutes(1).ToString('HH:mm'); $from=Now
        Set-ItemProperty $user Schedules ('[{"id":"livetest","time":"'+$at+'","days":"1111111","kind":"connect","on":true,"profile":"live-test"}]')
        Check 'a schedule' ((Wait-Event 'schedule' $from 100) -and (Get-Live).country -eq $land) "for $at"
        Remove-ItemProperty $user Schedules
    }
    Part 'App' {
        $null=Send @{action='connect';where='International';privacyMode=$true;profile='live-test'}; $null=Get-Live
        try {
            Open-App; Check 'opens' ([bool](Find 'Connected')) ''
            # Not the profile chosen last: the one this connection was made with.
            $was=(Get-Live).server; Click 'Find a new exit'; $r=Wait-Job1 60; $s=Get-Live; Check 'Find a new exit keeps the profile in use' ($r.stage -eq 'connected' -and $s.server -ne $was -and $s.country -eq $land) (Say $r)
            Start-Sleep 2; $was=$s.server; $town=$s.city; Click 'Another server in the same city'; $r=Wait-Job1 60; $s=Get-Live; Check 'Same city' ($r.stage -eq 'connected' -and $s.server -ne $was -and $s.city -eq $town) (Say $r)
            Start-Sleep 2; $was=$s; Set-ItemProperty $user EntryWarning '0'; Click 'Find a new entry'; $r=Wait-Job1 90; $s=Get-Live; Check 'New entry keeps the exit' ($r.stage -eq 'connected' -and $s.server -eq $was.server -and $s.relay -ne $was.relay) "$($was.relay) to $($s.relay), $($r.took) s"
            $s=Get-Live 'connected' { $s.port } 15; Start-Sleep 2; Check 'Overview shows the port' ([bool]($window.FindFirst('Descendants',[Windows.Automation.PropertyCondition]::new($ui::HelpTextProperty,"Port $($s.port)")))) "port $($s.port)"
            foreach ($page in 'Profiles','Networks','Automation','Protection','Firewall','Checks','DNS','Activity','Timeline','Speed','Route history','Settings','Obscura','Backup and help','App','Overview') { Click $page; Start-Sleep -Milliseconds 800; Check "page $page" (!$app.HasExited -and $window.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition).Count -gt 40) '' }
            Click 'Disconnect'; $r=Wait-Job1 60; Check 'Disconnect' ($r.stage -eq 'disconnected') (Say $r)
        } finally { Close-App }
    }
    Part 'Deck' {
        # Every press goes through the plugin, the installed helper and Obscura. The country of the key differs from the one before it.
        $null=Send ($any+$other); $null=Get-Live
        $settings=@{where='Countries';countries=$land;privacyMode=$true;showExit=$true}
        try {
            Open-Deck; $null=Use-Deck 'add' 'k' @{type='connect';settings=$settings}
            $r=Use-Deck 'shows' 'k' @{what=$other.countries;ms=15000}; Check 'the key shows the country in use' $r.ok $r.value
            $r=Press-Deck 'k' 800; $s=Get-Live; Check 'holding the key connects' ($r.stage -eq 'connected' -and $s.country -eq $land) (Say $r)
            $r=Use-Deck 'shows' 'k' @{what=$land;ms=15000}; Check 'and the key shows it' $r.ok $r.value
            $r=Press-Deck 'k'; $seen=Get-Country; Check 'pressing it disconnects' ($r.stage -eq 'disconnected' -and $seen -eq $home1) "$(Say $r) seen from $seen"
            Start-Sleep 3; $r=Press-Deck 'k'; $s=Get-Live; Check 'pressing it again connects' ($r.stage -eq 'connected' -and $s.country -eq $land) (Say $r)
            Start-Sleep 3; $was=$s; $null=Use-Deck 'change' 'k' @{settings=$settings+@{holdAction='city'}}; $r=Press-Deck 'k' 800; $s=Get-Live
            Check 'holding for another server in the same city' ($r.stage -eq 'connected' -and $s.city -eq $was.city -and $s.server -ne $was.server) (Say $r)
            # Held again while it compares routes, which is how a key cancels.
            Start-Sleep 3; $was=$s.server; $null=Use-Deck 'change' 'k' @{settings=$settings+@{method='compare'}}; $script:asked=Now; $null=Use-Deck 'press' 'k' @{hold=800}; Start-Sleep 12
            $from=$asked; $null=Use-Deck 'press' 'k' @{hold=800}; $script:asked=$from; $r=Wait-Job1 120; Check 'holding it again cancels and goes back' ($r.stage -eq 'cancelled' -and (Get-Live).server -eq $was) (Say $r)
            $pick=@($exits | Where-Object { $_.country_code -eq $other.countries })[0]
            Start-Sleep 5; $null=Use-Deck 'add' 'f' @{type='favorite';settings=@{server=[string]$pick.provider_id}}; $r=Press-Deck 'f'; Check 'the favourite key' ($r.stage -eq 'connected' -and (Get-Live).exit -eq $pick.id) (Say $r)
            Start-Sleep 3; $null=Use-Deck 'add' 'v' @{type='privacy';settings=@{}}; $r=Press-Deck 'v'; $shown=Use-Deck 'shows' 'v' @{what=$(if ($r.dnsOk) { 'CHECKED' } else { 'REVIEW' });ms=5000}
            # Mullvad's DNS test sees no lookups from some exits. Then the key has to say so.
            Check 'the privacy key' ($r.stage -eq 'leak' -and $r.mullvad -and $shown.ok -and ($r.dnsOk -or ($r.checked -eq 0 -and $shown.value -match 'DNS unknown'))) "$(Say $r) $($shown.value)"
            Start-Sleep 3; $null=Use-Deck 'add' 'w' @{type='firewall';settings=@{}}; $r=Press-Deck 'w'; $shown=Use-Deck 'shows' 'w' @{what='IPs';ms=9000}; Check 'the firewall key' ($r.stage -eq 'firewall' -and $shown.ok) $shown.value
            # The dial makes its own list, without the helper.
            Start-Sleep 3; $null=Use-Deck 'add' 'p' @{type='picker';settings=$settings}; $null=Use-Deck 'dial' 'p' @{event='touchTap'}; $shown=Use-Deck 'shows' 'p' @{what=$land;ms=60000}; Check 'the dial lists exits' $shown.ok $shown.value
            $script:asked=Now; $null=Use-Deck 'dial' 'p' @{event='dialDown'}; $r=Wait-Job1; Check 'and connects to one' ($r.stage -eq 'connected' -and (Get-Live).country -eq $land) (Say $r)
            $r=Use-Deck 'end' ''; Check 'the plugin ends with Stream Deck' ($r.value -eq 0) $r.value
        } finally { Close-Deck }
    }
    Part 'Rename' {
        # Renamed in the app while a network, a program, a schedule, a key and the connection itself use it.
        $old='live-test'; $new='live-renamed'; $value={ param($Name) try { (Get-ItemProperty $user).$Name | ConvertFrom-Json } catch {} }
        $used={ (& $value 'ActiveProfile').profile }; $names={ @((Get-Item "$user\Profiles").GetValueNames() -like 'live-*') -join ',' }
        $null=Send ($any+$other); $net=[string](Get-Live 'connected' { $s.network }).network
        try {
            $script:asked=Now; Set-ItemProperty $user Networks (ConvertTo-Json @(@{network=$net;profile=$old}) -Compress)
            $r=Wait-Job1 60 { [IO.File]::WriteAllText("$data\heartbeat",[string](Now)) }; Check 'a linked network connects with its profile' ($net -and $r.stage -eq 'connected' -and (& $used) -ceq $old -and (Get-Live).country -eq $land) (Say $r)
            Set-ItemProperty $user AppProfiles "[{`"app`":`"hopscura-none.exe`",`"profile`":`"$old`",`"auto`":true}]"
            Set-ItemProperty $user Schedules "[{`"id`":`"livetest`",`"time`":`"00:00`",`"days`":`"1111111`",`"kind`":`"connect`",`"on`":false,`"profile`":`"$old`"}]"
            Set-ItemProperty $user LastProfile "`"$old`""
            Open-Deck; $null=Use-Deck 'add' 'k' @{type='connect';settings=@{profile=$old;showExit=$true}}
            Open-App; $was=Get-Live; $ran=(Read-Data 'run.json').time
            Click 'Profiles'; Click "Edit $old"; Write-Field 'Profile name' $new; Click 'Save profile'
            foreach ($i in 1..20) { if ((& $names) -ceq $new) { break }; Start-Sleep -Milliseconds 250 }
            Check 'one profile, with the new name' ((& $names) -ceq $new) (& $names)
            foreach ($rule in 'Networks','AppProfiles','Schedules') { $is=@(& $value $rule | ForEach-Object { $_ })[0].profile; Check "$rule follows" ($is -ceq $new) $is }
            Check 'the profile chosen last follows' ((& $value 'LastProfile') -ceq $new) (& $value 'LastProfile')
            Check 'and the one in use' ((& $used) -ceq $new) (& $used)
            $r=Use-Deck 'has' 'k' @{name='profile';value=$new;ms=30000}; $is=(Use-Deck 'settings' 'k').value; Check 'the key follows, and keeps its other settings' ($r.ok -and $is.profile -ceq $new -and $is.showExit -eq $true) $is.profile
            # Two more rounds of the monitor, which looks at the network every ten seconds.
            $from=Now; $s=Get-Live 'connected' { $s.networkProfile -ceq $new -and (Now)-$from -gt 22000 } 35
            Check 'without reconnecting' ($s.networkProfile -ceq $new -and $s.server -eq $was.server -and (Read-Data 'run.json').time -eq $ran) "$($was.server), then $($s.server)"
            $r=Press-Deck 'k' 800; Check 'the key connects with the new name' ($r.stage -eq 'connected' -and (& $used) -ceq $new -and (Get-Live).country -eq $land) (Say $r)
            $r=Send @{action='connect';where='International';profile=$old}; Check 'the old name still works' ($r.stage -eq 'connected' -and (& $used) -ceq $new -and (Get-Live).country -eq $land) (Say $r)
            # Other capitals: Windows would keep the first ones.
            Start-Sleep 3; $new='Live-Renamed'; Click 'Profiles'; Click 'Edit live-renamed'; Write-Field 'Profile name' $new; Click 'Save profile'
            foreach ($i in 1..20) { if ((& $names) -ceq $new) { break }; Start-Sleep -Milliseconds 250 }; $is=@(& $value 'Networks' | ForEach-Object { $_ })[0].profile
            Check 'only other capitals' ((& $names) -ceq $new -and $is -ceq $new) "$(& $names), network $is"
        } finally { Close-App; Close-Deck }
    }
} finally {
    Write-Host "`nPutting your setup back" -ForegroundColor Cyan
    if ((Get-Service 'Obscura VPN Service').Status -ne 'Running') { $null=Send $any; $null=Get-Live }
    foreach ($name in $saved.Keys) { if ($null -eq $saved[$name]) { Remove-ItemProperty $user $name -ErrorAction SilentlyContinue } else { Set-ItemProperty $user $name $saved[$name] } }
    foreach ($name in 'live-test','live-renamed') { Remove-ItemProperty "$user\Profiles" $name -ErrorAction SilentlyContinue }
    $s=Read-Data 'state.json'
    if ($s.killSwitch -ne 'off') { $null=Send @{action='killswitch';mode='off'} }
    foreach ($name in 'tcp','padding','smallMtu','quantum','autoConnect','lan') { if ([bool]$s.obscura.$name -ne [bool]$first.obscura.$name) { $null=Send @{action='obscura';name=$name;on=[bool]$first.obscura.$name} } }
    $rules=$own; $relay=if ($rules.split) { @{only=[string]$rules.baseOnly; exclude=[string]$rules.baseExclude} } else { @{only=[string]$rules.only; exclude=[string]$rules.exclude} }; $keep=Get-Kept $relay
    # Rules can hold the country of the last exit, also while disconnected.
    $back=if ($first.exit) { $first.exit } else { @(@($exits | Where-Object country_code -EQ $rules.exitCountry)+@($exits | Where-Object country_code -NE $home1))[0].id }
    Reset-Rules @{action='connectExit';exit=$back}
    $dns=$first.dns.provider; if ($dns -and (Get-Live).dns.provider -ne $dns) { $null=Send @{action='dns';mode='set';provider=$dns;id=[string]$first.dns.id;device=[string]$first.dns.device} }
    if ($kill.on) { $null=Send @{action='killswitch';mode='on';lan=($kill.lan -ne $false)} }
    if ($first.state -eq 'disconnected') { $null=Send @{action='disconnect'} }
    $s=Get-Live $first.state
    Check 'your setup is back' ((Get-RuleText (Get-Policy | ConvertFrom-Json)) -eq (Get-RuleText $rules) -and $s.state -eq $first.state -and $s.exit -eq $first.exit -and $s.dns.provider -eq $dns -and $s.obscura.quantum -eq $first.obscura.quantum) "was $(Get-RuleText $rules), $($first.server)"
    Write-Host "$($s.state) $($s.server), first-hop rules $(Get-Policy), DNS $($s.dns.name), kill switch $($s.killSwitch)"
    Write-Host "$passed passed, $failed failed" -ForegroundColor $(if ($failed) {'Red'} else {'Green'})
}
if ($failed) { exit 1 }
