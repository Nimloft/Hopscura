# Kill switch, untrusted networks, program rules, schedules, daily summary and time-of-day ranking.
# Nothing here touches the real network, registry or Windows Filtering Platform.
$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'
$body=[scriptblock]::Create([IO.File]::ReadAllText($file))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
function Assert-Rejected([scriptblock]$operation,$why) { try { & $operation } catch { return $_.Exception.Message }; throw "Accepted: $why" }
$ProfilePattern='\A[A-Za-z0-9_-]{1,32}\z'; $DayLimit=35; $HourLimit=240
$StateKey='HKLM:\fake'; $SettingsKey='HKCU:\fake'; $ProfileKey='HKCU:\fake\Profiles'; $RuleProgram='C:\fake\obscura.exe'

# ---- The filter list itself
Initialize-KillSwitch
Assert-True ([HopscuraGate]::Sizes() -eq '200,40,72') "Structures do not match the Windows SDK: $([HopscuraGate]::Sizes())"
foreach ($lan in $true,$false) {
    $rules=[HopscuraGate]::Rules($lan)
    Assert-True ($rules.Count -lt [HopscuraGate]::MaxFilters) 'More filters than removal looks for'
    $layers=@($rules | Group-Object { "$($_.Layer)" })
    Assert-True ($layers.Count -eq 4) 'Both directions of IPv4 and IPv6 must be covered'
    foreach ($layer in $layers) {
        $all=@($layer.Group | Where-Object { !$_.When.Count })
        Assert-True ($all.Count -eq 1 -and !$all[0].Allow -and $all[0].Weight -eq 0) 'Each layer needs one lowest rule that blocks everything'
        Assert-True (!@($layer.Group | Where-Object { $_.Allow -and !$_.When.Count }).Count) 'A rule allows everything'
        foreach ($name in 'this PC','Obscura','VPN tunnel','DHCP') { Assert-True (@($layer.Group | Where-Object { $_.Name -eq $name -and $_.Allow }).Count -eq 1) "$name missing" }
        $near=@($layer.Group | Where-Object Name -eq 'local network'); $dns=@($layer.Group | Where-Object Name -eq 'DNS on the local network')
        Assert-True ($near.Count -eq [int]$lan -and $dns.Count -eq 2*[int]$lan) 'Local network choice ignored'
        if ($lan) { foreach ($d in $dns) { Assert-True (!$d.Allow -and $d.Weight -gt $near[0].Weight -and $d.Weight -lt 14) 'Router DNS would leak, or would be blocked inside the tunnel' } }
    }
}

# ---- Turning it on and off
$reg=@{}; $filters=0; $calls=@(); $vpn='connected'; $localDns=$false; $broken=$false
function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($Name) { if ($reg.ContainsKey("$LiteralPath|$Name")) { [pscustomobject]@{$Name=$reg["$LiteralPath|$Name"]} } } }
function Set-ItemProperty { param($LiteralPath,$Name,$Value) $reg["$LiteralPath|$Name"]=$Value }
function Test-Path { $true }
function Write-Host {}
function Write-Warning {}
function Write-Status($Stage,$Data) { $script:last=$Data; $script:stage=$Stage }
function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { $script:calls+=$(if ($Rehearse) {'try'} else {'set'}); if ($broken) { throw 'refused' }; if (!$Rehearse) { $script:filters=40 }; 40 }
function Clear-KillSwitchFilters { $script:calls+='clear'; $script:filters=0 }
function Get-KillSwitchFilters { $filters }
function Get-ObscuraState { [pscustomobject]@{State=$vpn; Exit=@{id='mullvad-nl-ams-wg-006'}} }
function Get-DnsTaskConfig { if ($localDns) { [pscustomobject]@{provider='custom'; servers=@('192.168.1.2')} } else { [pscustomobject]@{provider='custom'; servers=@('10.64.0.1','9.9.9.9')} } }
Assert-True ((Get-KillSwitchState 'connected') -eq 'off') 'On without being asked'
Invoke-KillSwitch 'test'
Assert-True (!$filters -and !(Get-KillSwitch).on) 'The test changed something'
Invoke-KillSwitch 'on' $false
Assert-True ($filters -and (Get-KillSwitch).on -and !(Get-KillSwitch).lan -and (Get-KillSwitchState 'connected') -eq 'on' -and $stage -eq 'killswitch') 'Did not turn on'
Assert-True ((Get-KillSwitchState 'connecting') -eq 'blocking') 'A dropped VPN is not reported as blocking'
$vpn='throws'; function Get-ObscuraState { throw 'Obscura is gone' }
Invoke-KillSwitch 'off'
Assert-True (!$filters -and !(Get-KillSwitch).on) 'Turning it off must work without Obscura'
function Get-ObscuraState { [pscustomobject]@{State=$vpn; Exit=@{id='mullvad-nl-ams-wg-006'}} }
$vpn='disconnected'; Invoke-KillSwitch 'on' $true
Assert-True (!$filters -and (Get-KillSwitchState $vpn) -eq 'ready') 'Blocked traffic before the first connection'
Assert-True ((Use-KillSwitch) -eq '' -and $filters) 'Did not start with the connection'
Invoke-KillSwitch 'off'; $localDns=$true
$null=Assert-Rejected { Invoke-KillSwitch 'on' } 'DNS on the local network'
$localDns=$false; $broken=$true; $vpn='connected'
$null=Assert-Rejected { Invoke-KillSwitch 'on' } 'filters Windows refused'
Assert-True (!(Get-KillSwitch).on) 'Says on after Windows refused'
# Changing the local network choice while it is on. A refusal must not end the protection there was.
$broken=$false; Invoke-KillSwitch 'on' $true
function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { if (!$Rehearse) { throw 'refused at the last step' }; 40 }
$null=Assert-Rejected { Invoke-KillSwitch 'on' $false } 'a change Windows refused'
Assert-True ((Get-KillSwitch).on -and (Get-KillSwitch).lan -and $filters) 'A refused change turned the kill switch off'
# The same change while the VPN is down and traffic is held.
$lanNow=$true; $vpn='connecting'
function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { $script:calls+=$(if ($Rehearse) {'try'} else {'set'}); if ($broken) { throw 'refused' }; if (!$Rehearse) { $script:filters=40; $script:lanNow=$Lan }; 40 }
Invoke-KillSwitch 'on' $false
Assert-True (!$lanNow -and !(Get-KillSwitch).lan) 'The local network stayed open after choosing to block it'
Assert-True ($last.text -match 'blocks the internet') "Said while traffic is held: $($last.text)"
Invoke-KillSwitch 'off'; $broken=$true; $vpn='connected'
Save-KillSwitch $true $true
Assert-True ((Use-KillSwitch) -eq 'refused') 'A refused kill switch must be reported without breaking the connection'
Save-KillSwitch $false $true; $broken=$false
$null=Assert-Rejected { Save-KillSwitch $true $true; Invoke-DnsAction 'set' '{"provider":"network"}' } 'DNS outside the VPN with the kill switch on'
Save-KillSwitch $false $true
'Kill switch checks passed'

# ---- Automation
$sent=@(); $accept=$true; $running=@()
function Save-LocalValue($Name,$Value) { $reg["$SettingsKey|$Name"]=$Value }
function Send-Request([hashtable]$Job) { if (!$accept) { return $false }; $script:sent+=$Job; $true }
function Get-RunningApps { $running }
function Set-Local($Name,$Value) { $reg["$SettingsKey|$Name"]=ConvertTo-Json -InputObject $Value -Compress -Depth 4 }
$on=[pscustomobject]@{State='connected'; Exit=@{id='x1'}}; $off=[pscustomobject]@{State='disconnected'}
$auto=New-Automation
Update-NetworkGuard $auto 'Cafe' $off
Assert-True (!$sent.Count) 'Acted while turned off'
Set-Local 'NetworkGuard' 1; Set-Local 'TrustedNetworks' @('Home')
Update-NetworkGuard $auto 'Home' $off
Assert-True (!$sent.Count) 'Acted on a trusted network'
$accept=$false; Update-NetworkGuard $auto 'Cafe' $off; $accept=$true
Update-NetworkGuard $auto 'Cafe' $off; Update-NetworkGuard $auto 'Cafe' $off
Assert-True ($sent.Count -eq 1 -and $sent[0].action -eq 'connect' -and $sent[0].privacyMode) 'Must connect once, and try again when another job was running'
Update-NetworkGuard $auto 'home' $off
Assert-True ($sent.Count -eq 2) 'Names must match exactly'
# The names the monitor remembers, and those a job left behind, may be from before a rename.
& {
    $at=[pscustomobject]@{State='connected'; Exit=@{id='x'}}; $keep=$reg.Clone()
    $reg["$ProfileKey|Trip"]='{}'; $reg["$SettingsKey|Renamed"]='[{"from":"Holiday","to":"Trip"}]'; $reg["$SettingsKey|LastProfile"]='"Holiday"'
    Assert-True ((Get-LastProfile) -ceq 'Trip') 'The profile chosen last is lost by a rename'
    foreach ($made in 'Holiday','Trip') {
        $reg["$SettingsKey|ActiveProfile"]="{`"exit`":`"x`",`"profile`":`"$made`"}"
        Assert-True ((Get-UsedProfile $at) -ceq 'Trip' -and (Test-ActiveProfile 'Holiday' $at) -and (Test-ActiveProfile 'Trip' $at) -and !(Test-ActiveProfile 'Work' $at) -and !(Test-ActiveProfile '' $at)) "The profile in use after a rename, from $made"
    }
    $reg["$SettingsKey|ActiveProfile"]='{"exit":"x","profile":""}'
    Assert-True ((Test-ActiveProfile '' $at) -and !(Test-ActiveProfile 'Trip' $at)) 'A connection without a profile'
    $reg.Clear(); foreach ($k in $keep.Keys) { $reg[$k]=$keep[$k] }
}
Set-Local 'LastProfile' 'Travel'
Update-NetworkGuard $auto 'Home' $off; Update-NetworkGuard $auto 'Hotel' $off
Assert-True ($sent.Count -eq 3 -and !$sent[2].profile) 'Used a profile that no longer exists'
$reg["$ProfileKey|Travel"]='{}'
Update-NetworkGuard $auto 'Airport' $on
Update-NetworkGuard $auto 'Airport' $off
Assert-True ($sent.Count -eq 3) 'Undid a manual disconnect'

# A task that failed is tried again, a few times. One that somebody ended is not.
$t=[datetime]'2026-12-21T20:00:00'      # A Monday
$ended=$null; function Get-LastRun { $ended }
function End-Run($Stage) { $script:ended=[pscustomobject]@{stage=$Stage; time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()} }
$sent=@(); $auto=New-Automation; $clock=$t
Update-NetworkGuard $auto 'Hotel' $off '' $clock; End-Run 'error'
Update-NetworkGuard $auto 'Hotel' $off '' $clock.AddSeconds(50)
Assert-True ($sent.Count -eq 1) 'Tried again too soon'
foreach ($minutes in 1,2,5,10) { $clock=$clock.AddMinutes($minutes); Update-NetworkGuard $auto 'Hotel' $off '' $clock; End-Run 'error' }
Assert-True ($sent.Count -eq 5 -and $auto.note -match '^Trying again') "Tries after failing: $($sent.Count)"
foreach ($i in 1..3) { $clock=$clock.AddMinutes(20); Update-NetworkGuard $auto 'Hotel' $off '' $clock }
Assert-True ($sent.Count -eq 5 -and $auto.note -match 'not protected') 'Must stop after five, and say so'
Update-NetworkGuard $auto 'Cafe' $off '' $clock
Assert-True ($sent.Count -eq 6) 'Another network starts over'
foreach ($stage in 'cancelled','disconnected','connected') {
    $sent=@(); $auto=New-Automation
    Update-NetworkGuard $auto 'Hotel' $off '' $t; End-Run $stage; Update-NetworkGuard $auto 'Hotel' $off '' $t.AddHours(1)
    Assert-True ($sent.Count -eq 1) "Connected again after: $stage"
}
$sent=@(); $auto=New-Automation; Update-NetworkGuard $auto 'Hotel' $off '' $t; End-Run 'error'
Update-NetworkGuard $auto 'Hotel' ([pscustomobject]@{State='connecting'}) '' $t.AddMinutes(1); Update-NetworkGuard $auto 'Hotel' $off '' $t.AddHours(1)
Assert-True ($sent.Count -eq 1) 'Connected again after Obscura was stopped while it tried by itself'
# A network that is also linked to a profile: the link asks for the first connection, and the tries after it use that profile.
$sent=@(); $auto=New-Automation; $clock=$t
Update-NetworkGuard $auto 'Hotel' $off '' $clock 'Work'; End-Run 'error'
Assert-True (!$sent.Count) 'Asked twice for the first connection of a linked network'
foreach ($minutes in 1,2,5,10) { $clock=$clock.AddMinutes($minutes); Update-NetworkGuard $auto 'Hotel' $off '' $clock 'Work'; End-Run 'error' }
Assert-True ($sent.Count -eq 4 -and !@($sent | Where-Object { $_.profile -ne 'Work' }).Count) "Tries on a linked network: $($sent.Count), with $($sent.profile)"
Update-NetworkGuard $auto 'Hotel' $off '' $clock.AddMinutes(20) 'Work'
Assert-True ($sent.Count -eq 4 -and $auto.note -match 'not protected') 'Must stop on a linked network too, and say so'
$sent=@(); $auto=New-Automation; Update-NetworkGuard $auto 'Hotel' $off '' $t 'Work'; End-Run 'cancelled'; Update-NetworkGuard $auto 'Hotel' $off '' $t.AddHours(1) 'Work'
Assert-True (!$sent.Count) 'Connected again after the person cancelled on a linked network'
# Obscura's service has stopped: connecting starts it. Silent for another reason: say so.
$sent=@(); $auto=New-Automation; Update-NetworkGuard $auto 'Hotel' $null 'stopped' $t
Assert-True ($sent.Count -eq 1) 'Did not connect while the service was stopped'
$sent=@(); $auto=New-Automation; foreach ($i in 1..2) { Update-NetworkGuard $auto 'Hotel' $null '' $t }
Assert-True (!$auto.note) 'Warned at once'
Update-NetworkGuard $auto 'Hotel' $null '' $t
Assert-True (!$sent.Count -and $auto.note -match 'does not answer') 'Said nothing while Obscura does not answer'
Update-NetworkGuard $auto 'Hotel' $off '' $t
Assert-True ($sent.Count -eq 1) 'Did not connect once Obscura answers'

$sent=@(); $auto=New-Automation
Set-Local 'AppProfiles' @(@{app='..\evil.exe';profile='Game';auto=$true},@{app='game.exe';profile='Game';auto=$true},@{app='work.exe';profile='Work';auto=$false})
Update-AppProfile $auto $on 0 $t
Assert-True (!$auto.pending) 'Rule matched with nothing running'
$running=@('game')
foreach ($i in 1..4) { Update-AppProfile $auto $on 100 $t.AddSeconds(5+$i) }
Update-AppProfile $auto $on 5e6 $t.AddSeconds(10)
Assert-True (!$sent.Count) 'Switched during a download'
foreach ($i in 1..5) { Update-AppProfile $auto $on 100 $t.AddSeconds(11+$i) }
Assert-True ($sent.Count -eq 1 -and $sent[0].profile -eq 'Game') 'Did not switch when quiet'
Set-Local 'ActiveProfile' @{exit='x1';profile='Game'}
$running=@()
foreach ($i in 1..7) { Update-AppProfile $auto $on 0 $t.AddSeconds(30+$i) }
Assert-True ($sent.Count -eq 2 -and $sent[1].profile -eq 'Travel') 'Did not switch back'
# The profile to go back to gets another name while the program is open, and then another profile takes the old one.
& {
    $keep=$reg.Clone(); $mine=New-Automation; $script:back=@()
    function Send-Request($Job) { $script:back+=$Job.profile; $true }
    Set-Local 'ActiveProfile' @{exit='x1';profile='Travel'}; $running=@('game'); $reg["$ProfileKey|Game"]='{}'
    foreach ($i in 1..6) { Update-AppProfile $mine $on 0 $t.AddSeconds(200+$i) }
    Set-Local 'ActiveProfile' @{exit='x1';profile='Game'}
    $reg.Remove("$ProfileKey|Travel"); $reg["$ProfileKey|Trip"]='{}'; Set-Local 'Renamed' @(@{from='Travel';to='Trip'})
    Update-AppProfile $mine $on 0 $t.AddSeconds(210)
    $reg["$ProfileKey|Travel"]='{}'; $running=@()
    foreach ($i in 1..7) { Update-AppProfile $mine $on 0 $t.AddSeconds(220+$i) }
    Assert-True (($back -join ',') -ceq 'Game,Trip') "Went back to another profile: $back"
    # A job that began before the rename notes the name of now.
    $reg.Remove("$ProfileKey|Travel"); $ProfileName='Travel'; $null=try { Complete-Connection 'x1' } catch {}
    Assert-True (($reg["$SettingsKey|ActiveProfile"] | ConvertFrom-Json).profile -ceq 'Trip') 'Noted the old name'
    $reg.Clear(); foreach ($k in $keep.Keys) { $reg[$k]=$keep[$k] }
}
# Ask first
$running=@('work')
Update-AppProfile $auto $on 0 $t.AddSeconds(60)
Assert-True ($auto.offer.profile -eq 'Work' -and $sent.Count -eq 2) 'Must ask first'
$reg["$SettingsKey|AppAnswer"]="wrong yes"; Update-AppProfile $auto $on 0 $t.AddSeconds(61)
Assert-True ($sent.Count -eq 2) 'Accepted an answer to another question'
$reg["$SettingsKey|AppAnswer"]="$($auto.offer.id) yes"; Update-AppProfile $auto $on 0 $t.AddSeconds(62)
Assert-True ($sent.Count -eq 3 -and !$auto.offer) 'Answer ignored'
$running=@(); Update-AppProfile $auto $on 0 $t.AddSeconds(70)
Assert-True (!$auto.pending) 'Offered to undo a switch that never became active'
$running=@('game'); Update-AppProfile $auto $off 0 $t.AddSeconds(80)
Assert-True (!$auto.pending) 'Connected a VPN that was off'
$auto=New-Automation; $running=@('game'); Set-Local 'ActiveProfile' @{exit='x1';profile=''}
Update-AppProfile $auto $on 9e6 $t; Update-AppProfile $auto $on 9e6 $t.AddSeconds(125)
Assert-True (!$auto.pending -and $auto.note -match 'busy' -and $sent.Count -eq 3) 'Kept waiting on a busy connection'

$items=@(@{id='a';time='20:00';days='1000000';kind='connect';profile='Travel';on=$true},@{id='b';time='23:55';days='0000001';kind='dns';provider='quad9';on=$true}) | ForEach-Object { [pscustomobject]$_ }
Assert-True ((Get-DueSchedule $items $t.AddMinutes(9) $null).Item.id -eq 'a') 'Schedule not due'
Assert-True (!(Get-DueSchedule $items $t.AddMinutes(10) $null) -and !(Get-DueSchedule $items $t.AddMinutes(-1) $null) -and !(Get-DueSchedule $items $t.AddDays(1) $null)) 'Ran at the wrong time'
Assert-True ((Get-DueSchedule $items ([datetime]'2026-12-21T00:03:00') $null).Item.id -eq 'b') 'Lost over midnight'
Assert-True (!(Get-DueSchedule $items $t ([pscustomobject]@{a='2026-12-21 20:00'}))) 'Ran twice'
foreach ($bad in @{time='25:00'},@{days='1'},@{kind='dns';provider='network'},@{kind='run'},@{profile='a b'},@{on=$false},@{id='../x'}) {
    $x=@{id='a';time='20:00';days='1111111';kind='connect';profile='Travel';on=$true}; foreach ($k in $bad.Keys) { $x[$k]=$bad[$k] }
    Assert-True (!(Get-DueSchedule @([pscustomobject]$x) $t $null)) "Bad schedule accepted: $($bad.Keys)"
}
$sent=@(); $auto=New-Automation; Set-Local 'Schedules' $items
$accept=$false; Update-Schedule $auto $off $null $t; $accept=$true
foreach ($i in 0..3) { Update-Schedule $auto $off $null $t.AddMinutes($i) }
Assert-True ($sent.Count -eq 1 -and $sent[0].profile -eq 'Travel') 'A schedule must run once, and wait its turn'
Set-Local 'ActiveProfile' @{exit='x1';profile='Travel'}; $reg.Remove("$SettingsKey|ScheduleRuns")
Update-Schedule $auto $on $null $t
Assert-True ($sent.Count -eq 1) 'Reconnected to the profile already in use'
# ---- Exit rotation
$sent=@(); $auto=New-Automation; Set-Local 'ActiveProfile' @{exit='x1';profile='Travel'}
Update-Rotation $auto $on 0 $t
Assert-True (!$auto.rotateAt) 'Rotates while turned off'
Set-Local 'RotateHours' 4
Update-Rotation $auto $on 0 $t
Assert-True ($auto.rotateAt -eq [DateTimeOffset]::new($t.AddHours(4)).ToUnixTimeMilliseconds()) 'Wrong time for the next exit'
foreach ($i in 1..200) { Update-Rotation $auto $on 0 $t.AddHours(3) }
Assert-True (!$sent.Count) 'Rotated early'
$auto=New-Automation; Update-Rotation $auto $on 0 $t.AddHours(4)
Assert-True ($auto.since -eq $t) 'Restarting the app must not start the wait again'
foreach ($i in 1..300) { Update-Rotation $auto $on 120000 $t.AddHours(4) }
Assert-True (!$sent.Count) 'Interrupted a call'
$auto.app='game.exe'; foreach ($i in 1..200) { Update-Rotation $auto $on 0 $t.AddHours(4) }
Assert-True (!$sent.Count) 'Interrupted a program with its own profile'
$auto.app=''; foreach ($i in 1..5) { Update-Rotation $auto $on 0 $t.AddHours(4).AddSeconds($i) }
Assert-True ($sent.Count -eq 1 -and $sent[0].newExit -and $sent[0].profile -eq 'Travel' -and $sent[0].why -eq 'rotate') 'Must move once, within the same profile'
Update-Rotation $auto ([pscustomobject]@{State='connected'; Exit=@{id='x2'}}) 0 $t.AddHours(5)
Assert-True ($auto.since -eq $t.AddHours(5)) 'A new exit must start the wait again'
# Background traffic in bursts keeps the average up. Half an hour late, a short gap is enough.
$sent=@(); $auto=New-Automation; Set-Local 'RotateFrom' @{exit='x1';time=[DateTimeOffset]::new($t).ToUnixTimeMilliseconds()}
$bursts=@(0,0,0,0,0,0,0,0,0,9e6)
foreach ($i in 0..199) { Update-Rotation $auto $on $bursts[$i%10] $t.AddMinutes(269) }
Assert-True (!$sent.Count) 'Used a short gap too early'
foreach ($i in 1..300) { Update-Rotation $auto $on 120000 $t.AddMinutes(271) }
foreach ($i in 1..7) { Update-Rotation $auto $on 0 $t.AddMinutes(271) }
Update-Rotation $auto $on 120000 $t.AddMinutes(271)
Assert-True (!$sent.Count) 'Interrupted a call that was late to move'
foreach ($i in 0..199) { Update-Rotation $auto $on $bursts[$i%10] $t.AddMinutes(272) }
Assert-True ($sent.Count -eq 1 -and $sent[0].why -eq 'rotate') 'Background traffic must not stop the move for ever'
$auto=New-Automation; Set-Local 'RotateFrom' @{exit='x1';time=[DateTimeOffset]::new($t).ToUnixTimeMilliseconds()}
Update-Rotation $auto $on 0 $t.AddHours(14)
Assert-True ($auto.since -eq $t.AddHours(14)) 'A night with the PC off counted as time on the exit'

# ---- Timeline
$fine=@{health='ok'}; $seen=@{}
function Get-Kinds { param($State,$Server,$Kill='on',$Quality=$fine,$Blocked='',$Expected=$false) (@(Get-MonitorEvents $seen $State $Server 'City' $Kill $Quality $Blocked $Expected) | ForEach-Object { $_.k }) -join ',' }
$steps=@(
    @('connected','a','on','',$false,''),@('connecting','','blocking','',$false,'drop,blocking'),@('connecting','','blocking','',$false,''),
    @('connected','b','on','',$false,'back'),@('connecting','','on','',$true,''),@('connected','c','on','',$true,''),@('connected','c','on','',$false,''),
    @('connected','d','on','',$false,'moved'),@('disconnected','','off','',$false,'off'),@('connecting','','off','',$false,''),@('connected','d','on','',$false,'on'),
    @('disconnected','','off','Exit in GB',$false,'strict'))
foreach ($s in $steps) { $got=Get-Kinds $s[0] $s[1] $s[2] $fine $s[3] $s[4]; Assert-True ($got -eq $s[5]) "Timeline: $($s[0]) $($s[1]) gave '$got', expected '$($s[5])'" }
$null=Get-Kinds 'connected' 'a'
$bad=@{health='slow';reason='loss';failedProbes=3;probeWindow=5}
Assert-True ((Get-Kinds 'connected' 'a' 'on' $bad) -eq 'loss' -and !(Get-Kinds 'connected' 'a') -and !(Get-Kinds 'connected' 'a' 'on' $bad)) 'A flapping warning must be noted once'
$keep=$env:LOCALAPPDATA; $env:LOCALAPPDATA=Join-Path ([IO.Path]::GetTempPath()) "hopscura-$([guid]::NewGuid().ToString('N'))"
try {
    $null=New-Item -ItemType Directory "$env:LOCALAPPDATA\Hopscura"; $log="$env:LOCALAPPDATA\Hopscura\events.ndjson"
    [IO.File]::WriteAllText($log,('{"k":"drop","t":1,"server":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}'+"`n")*4000)
    Write-Event 'back' @{server='nl-ams'}
    $lines=[IO.File]::ReadAllLines($log)
    Assert-True ($lines.Count -eq 501 -and ($lines[-1] | ConvertFrom-Json).k -eq 'back') 'The timeline grows without limit'
    Set-Local 'Timeline' 0; Write-Event 'off'
    Assert-True ([IO.File]::ReadAllLines($log).Count -eq 501) 'Wrote to a timeline that is turned off'
} finally { Remove-Item -LiteralPath $env:LOCALAPPDATA -Recurse -Force; $env:LOCALAPPDATA=$keep }
Assert-True ((Read-CurlRate 0 '25000000 0.5 1.5') -eq 200 -and (Read-CurlRate 28 '1000000 1 9') -eq 1 -and $null -eq (Read-CurlRate 22 '100 0 1') -and $null -eq (Read-CurlRate 0 '')) 'Wrong speed'
'Automation checks passed'

# ---- Summary and time of day
$ledger=New-Ledger
$steps=@('connected','a',0),@('connected','a',1),@('connecting','',2),@('connected','b',3),@('connecting','',4,$true),@('disconnected','',5),@('connected','b',4000)
foreach ($s in $steps) { Add-Moment $ledger $t.AddSeconds($s[2]) $s[0] $s[1] ([bool]$s[3]) }
Add-LedgerSample $ledger 'a' 30 $t; Add-LedgerSample $ledger 'a' $null $t
Assert-True ($ledger.day.up -eq 2 -and $ledger.day.off -eq 3 -and $ledger.day.drops -eq 1) "Wrong day: $($ledger.day | ConvertTo-Json -Compress)"
Save-Ledger $ledger $t
Add-Moment $ledger $t.AddSeconds(4001) 'connected' 'b' $false
Save-Ledger $ledger $t
$days=@(Read-LocalList 'Days')
Assert-True ($days.Count -eq 1 -and $days[0].up -eq 3 -and $days[0].drops -eq 1 -and $days[0].fail -eq 1 -and $days[0].exits.b -eq 2) "Days not added up: $($days | ConvertTo-Json -Compress)"
Add-Moment $ledger ([datetime]'2026-12-21T23:59:59') 'connected' 'b' $false
Add-Moment $ledger ([datetime]'2026-12-22T00:00:01') 'connected' 'b' $false
Save-Ledger $ledger $t
Assert-True (@(Read-LocalList 'Days').Count -eq 2) 'Midnight did not start a new day'
$many=@(foreach ($i in 0..60) { [pscustomobject]@{d=$t.AddDays(-$i).ToString('yyyy-MM-dd');up=1} })
Assert-True (@(Merge-Day $many (New-Day $t)).Count -eq 35) 'History grows without limit'

$evening=@(foreach ($i in 1..20) { @{x='nl-ams';b=5;ms=90}; @{x='nl-ams';b=2;ms=20}; @{x='de-fra';b=5;ms=40} }) + @{x='be-bru';b=5;ms=5}
$hours=@(Merge-Hours @() $evening '2026-12-21')
$scores=Get-HourScores $hours $t
Assert-True ($scores['nl-ams'].busy -and !$scores['de-fra'].busy -and !$scores.ContainsKey('be-bru')) 'Evening slowdown not learned, or learned from one reading'
$rows=@(foreach ($n in 'nl-ams','de-fra','be-bru') { [pscustomobject]@{Exit=@{ID="mullvad-$n";Server=$n};Total=$null} })
$none=[pscustomobject]@{}
Assert-True ((Get-LearnedOrder $rows $none 0 $scores | Sort-Object Score | Select-Object -First 1).Exit.Server -eq 'de-fra') 'The slow evening exit was preferred'
Assert-True (!(Get-HourScores $hours $t.AddDays(40)).Count) 'Used stale readings'
foreach ($i in 1..3) { $hours=@(Merge-Hours $hours (1..100 | ForEach-Object { @{x='nl-ams';b=5;ms=20} }) '2026-12-21') }
Assert-True ([math]::Abs(($hours | Where-Object { $_.x -eq 'nl-ams' -and $_.b -eq 5 }).ms-20) -lt 20) 'An exit that improved stays marked as slow'
'Summary and time-of-day checks passed'
