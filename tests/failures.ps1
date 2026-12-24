# What happens when something goes wrong halfway. Each action that moves the VPN runs once without trouble, to count its
# steps. Then it runs again for every step, with that step failing once, failing from then on, or Cancel pressed during it, also when
# nothing can be sent to Obscura after that.
# Afterwards you must be where the action says you are: at the new exit, back on the earlier connection with its rules, or
# told that going back did not work. Nothing on this PC changes: Obscura, the firewall, the registry and time are replaced.
#   -Tool  another Hopscura.cmd to check, such as one from before a fix
#   -Part  1/3, 2/3 or 3/3 to run it in parts side by side. Without it, everything runs.
param([ValidatePattern('^[1-9]/[1-9]$')][string]$Part = '1/1',[string]$Tool = (Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'))
$ErrorActionPreference='Stop'
$body=[scriptblock]::Create([IO.File]::ReadAllText((Resolve-Path $Tool)))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    . ([scriptblock]::Create($fn.Extent.Text.Replace('[Diagnostics.Stopwatch]::StartNew()','(New-TestClock)')))
}
$StateKey='HKLM:\fake'; $SettingsKey='HKCU:\fake'; $ProfileKey='HKCU:\fake\Profiles'; $ObscuraApi='api'; $CancelFile='cancel'
$relays=@(@{id='AMS-001';ip_v4='8.8.8.8';country_code='nl';city_name='Amsterdam'},@{id='AMS-002';ip_v4='8.8.4.4';country_code='nl';city_name='Amsterdam'},
    @{id='LON-001';ip_v4='1.1.1.1';country_code='gb';city_name='London'},@{id='LON-002';ip_v4='1.0.0.1';country_code='gb';city_name='London'})
$exits=@(@{id='old-exit';country_code='de'},@{id='new-exit';country_code='fr'},@{id='other-exit';country_code='fr'})

# ---- The pretend PC. Every contact with it is a step that can go wrong.
function Step([string]$Kind) {
    $w=$script:world; $w.steps++
    if ($Kind -in 'send','sample') { $w.lastWork=$w.steps }
    if ($w.steps -eq $w.at) { $w.kind=$Kind; if ($w.mode -like 'cancel*') { $w.cancel=$true } }
    if (($w.mode -eq 'once' -and $w.steps -eq $w.at) -or ($w.mode -eq 'lasting' -and $w.steps -ge $w.at -and $Kind -eq $w.kind) -or
        ($w.mode -eq 'cancel, then stuck' -and $w.steps -gt $w.at -and $Kind -eq 'send')) { throw "Simulated: $Kind failed." }
}
function New-TestClock { New-Object psobject | Add-Member -PassThru NoteProperty From $world.seconds | Add-Member -PassThru ScriptProperty Elapsed { [timespan]::FromSeconds($script:world.seconds-$this.From) } }
function Start-Sleep { param($Seconds=0,$Milliseconds=0) $script:world.seconds+=$Seconds+$Milliseconds/1000 }
function Test-Path { param([Alias('LiteralPath')]$Path,$PathType) $Path -ne 'cancel' -or $world.cancel }
function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($world.registry.ContainsKey([string]$Name)) { [pscustomobject]@{$Name=$world.registry[$Name]} } }
function Set-ItemProperty { param($LiteralPath,$Name,$Value) if ($Name -eq 'RelayPolicy') { Step 'registry' }; $world.registry[$Name]=$Value }
function Get-NetFirewallRule { if ($world.blocks.Count) { 'rule' } }
function Get-NetFirewallAddressFilter { param([Parameter(ValueFromPipeline)]$Rule) process { [pscustomobject]@{RemoteAddress=$world.blocks} } }
function Set-RelayRule([string[]]$Addresses) { Step 'firewall'; $world.blocks=@($Addresses | Where-Object { $_ }) }
function Read-Json($Url) { Step 'list'; if ($Url -like '*relays') { $relays | ForEach-Object { [pscustomobject]$_ } } else { [pscustomobject]@{exits=@($exits | ForEach-Object { [pscustomobject]$_ })} } }
function Invoke-ObscuraService($Command) {
    $to=$Command.setTunnelArgs
    if (!$to) { return }
    Step 'send'
    if (!$to.active) { $world.next=@{state='disconnected'}; $world.wait=1; return }
    $id=[string]$to.args.exit.exit.id
    # As Obscura does: asked for the exit in use, it keeps the entry server it has.
    if ($world.vpn.state -eq 'connected' -and $world.vpn.exit.id -eq $id -and !$world.next) { return }
    $entry=@($relays | Where-Object { ($_.ip_v4 -in $world.blocks) -eq ($world.mode -eq 'refused' -and $id -ne 'old-exit') })[0]
    $world.vpn=@{state='connecting';exit=$null;relay=$null;asked=$id}
    $world.next=if (!$entry -or ($world.mode -eq 'dead' -and $id -ne 'old-exit')) { $null } else { @{state='connected';exit=@($exits | Where-Object { $_.id -eq $id })[0];relay=$entry} }
    $world.wait=2
}
function Get-Service { param($Name,$ErrorAction) Step 'service'; [pscustomobject]@{Status=$world.service;StartType='Automatic'} | Add-Member -PassThru ScriptMethod Start { Step 'start'; $script:world.service='Running' } }
function Get-ObscuraState {
    if ($world.service -ne 'Running') { throw 'The Obscura VPN service is not responding.' }
    Step 'status'
    if ($world.next -and --$world.wait -lt 0) { $world.vpn=$world.next; $world.next=$null }
    $v=$world.vpn; $id=if ($v.exit) { $v.exit.id } else { $v.asked }
    [pscustomobject]@{State=$v.state;Exit=[pscustomobject]@{id=$v.exit.id;provider_id=$v.exit.id;country_code=$v.exit.country_code;city_name='x'};Relay=[pscustomobject]@{id=$v.relay.id;country_code=$v.relay.country_code;city_name=$v.relay.city_name}
        Transport='quic';ConnectError=$null;TunnelArgs=$(if ($id) { [pscustomobject]@{exit=[pscustomobject]@{exit=[pscustomobject]@{id=$id}}} });LastExit=[pscustomobject]@{exit=[pscustomobject]@{id='old-exit'}}}
}
function Get-TunnelSource { Step 'adapter'; '10.0.0.2' }
# curl does not throw. Without an answer there is no sample.
function Read-TunnelSample { try { Step 'sample' } catch { return }; [pscustomobject]@{Ms=$(if ($world.vpn.exit.id -eq $fast) { 10 } else { 50 });Loc='FR'} }
function Complete-Connection($Id) { '' }
function Use-ProfileDns { '' }
function Get-ObscuraStatus {}; function Close-OutsideConnection {}; function Update-WireGuardKey {}; function Add-Benchmark {}; function Get-LastRelayRace {}; function Out-Host {}; function Write-Host {}; function Write-Warning {}
function Write-Status($Stage,$Data) { $script:world.stage=$Stage; if ($Data) { $script:world.said=[string]$Data.exit } }

# ---- The actions
$oldRules='{"only":"","exclude":"GB"}'; $oldBlocks='1.0.0.1,1.1.1.1'
$strictRules='{"only":"","exclude":"GB,DE","split":true,"strict":true,"exitCountry":"DE","baseOnly":"","baseExclude":"GB"}'
$row={ param($Id) [pscustomobject]@{Total=$null;Exit=[pscustomobject]@{ID=$Id;Server=$Id;City='x';Code='FR'}} }
$PerVisit=2; $SpeedMB=0; $CompareRoutes=$false; $CompareSpeed=$false; $Rounds=1; $BothHops=''; $ClearRelayFilter=$false; $ProfileName=''
$connect={ Invoke-ConnectExit (& $row 'new-exit') }
$test={ Invoke-ExitTest @((& $row 'new-exit'),(& $row 'other-exit')) }
$actions=@(
    @{name='Connect'; run=$connect; ends='new-exit'}
    @{name='Connect from strict rules'; run=$connect; ends='new-exit'; from=$strictRules}
    @{name='Connect with strict and different countries'; run=$connect; ends='new-exit'; strict=$true}
    @{name='Connect while disconnected'; run=$connect; ends='new-exit'; off=$true}
    @{name='Connect after the service hung'; run={ Start-ObscuraService; & $connect }; ends='new-exit'; off=$true; first=$true; hung=$true}
    @{name='Exit test, first wins'; run=$test; ends='new-exit'}
    @{name='Exit test, last wins'; run=$test; ends='other-exit'}
    @{name='Exit test with strict rules'; run=$test; ends='other-exit'; from=$strictRules; strict=$true}
    @{name='Exit test while disconnected'; run=$test; ends='other-exit'; off=$true}
    @{name='New entry'; run={ Invoke-NewEntry }; ends='old-exit'; entry=$true}
    @{name='New entry from strict rules'; run={ Invoke-NewEntry }; ends='old-exit'; entry=$true; from=$strictRules}
    @{name='Reconnect'; run={ Invoke-ObscuraSetting 'reconnect' $false }; ends='old-exit'; finishes=$true}
    @{name='Reconnect with strict rules'; run={ Invoke-ObscuraSetting 'reconnect' $false }; ends='old-exit'; from=$strictRules; finishes=$true}
)
function Invoke-Case($Action,[string]$Mode,[int]$At) {
    $rules=if ($Action.from) { $Action.from } else { $oldRules }
    $script:world=@{service=$(if ($Action.hung) { 'Stopped' } else { 'Running' });steps=0;at=$At;mode=$Mode;kind='';cancel=$false;seconds=0.0;lastWork=0;stage='';said='';next=$null;wait=0;registry=@{RelayPolicy=$rules};blocks=$oldBlocks.Split(',')
        vpn=$(if ($Action.off) { @{state='disconnected'} } else { @{state='connected';exit=$exits[0];relay=$relays[0]} })}
    $script:fast=$Action.ends; $script:RelayReady=$false; $script:RulesBefore=$null; $script:DropSkip=$false
    # The new connection has other rules, so going back has to change them too.
    $Policy=New-RelayPolicy '' 'NL'
    $StrictCountries=[bool]$Action.strict; $SeparateCountries=[bool]$Action.strict
    $why=''
    try { $null=& $Action.run } catch { $why=$_.Exception.Message; $gaveUp=$_.Exception -is [OperationCanceledException] }
    $w=$script:world; $pressed=$Mode -like 'cancel*' -and $w.cancel
    # Let whatever was asked for last finish.
    if ($w.next) { $w.vpn=$w.next }
    $v=$w.vpn; $here=if ($v.state -eq 'connected') { $v.exit.id } else { $v.state }
    $before=if ($Action.off) { 'disconnected' } else { 'old-exit' }
    if (!$why) {
        if ($w.stage -ne 'connected' -or $here -ne $w.said) { return "said $($w.stage) $($w.said), but you are at: $here" }
        # When one exit of a test cannot be used, the other may win.
        if ($here -ne $Action.ends -and ($Mode -eq 'none' -or $Action.run -ne $test)) { return "ended at the wrong exit: $here" }
        if (!(Test-Relay ($w.registry.RelayPolicy | ConvertFrom-Json) $v.relay)) { return 'said it worked, through an entry server the rules do not allow' }
        if ($Action.entry -and $v.relay.id -eq 'AMS-001') { return 'said it worked, but the entry server is the same' }
        # Reconnecting ends where it began, so it finishes instead of stopping halfway.
        # Too late to stop is fine only when nothing was left to do.
        if ($pressed -and !$Action.finishes -and $w.lastWork -ge $At) { return 'ignored Cancel' }
        return
    }
    if ($Mode -eq 'none') { return "failed without a reason: $why" }
    $admits=$why -match 'could not be put back|could not disconnect again|or go back to the old one|could not reconnect. Connect again'
    if ($Mode -eq 'cancel' -and !$gaveUp) { return "Cancel ended in an error: $why" }
    # A first connection that fails has nothing to go back to. Obscura may keep trying, and nothing is claimed.
    if ($Action.off -and ($Action.first -or $Action.run -eq $connect) -and !$gaveUp) { return }
    if ($here -ne $before) { if (!$admits) { return "left you at $here, and only said: $why" }; return }
    # With one failure, everything needed for going back works, so the rules must be back too and nothing may be left to do.
    if ($Mode -in 'lasting','cancel, then stuck') { return }
    if ($admits) { return "went back, but said it did not: $why" }
    if (!$Action.off -and $w.registry.RelayPolicy) {
        $now=$w.registry.RelayPolicy | ConvertFrom-Json; $old=$rules | ConvertFrom-Json
        foreach ($field in 'only','exclude','relay','skip','split','strict','exitCountry') { if ([string]$now.$field -ne [string]$old.$field) { return "went back with other rules: $($w.registry.RelayPolicy)" } }
        if ((@($w.blocks | Sort-Object) -join ',') -ne $oldBlocks) { return "went back with other blocked servers: $($w.blocks -join ',')" }
        if (!(Test-Relay $old $v.relay)) { return "went back through $($v.relay.id), which the rules do not allow" }
    }
}

$runs=0; $wrong=[ordered]@{}
$turn,$parts=[int[]]($Part -split '/'); $i=0
$actions=@($actions | Where-Object { $i++ % $parts -eq $turn-1 }); $i=0
foreach ($action in $actions) {
    $found=Invoke-Case $action 'none' 0; $runs++
    if ($found) { $wrong["$($action.name): $found"]=@('without any failure'); continue }
    $count=$world.steps
    $cases=@(foreach ($mode in 'once','lasting','cancel','cancel, then stuck') { foreach ($at in 1..$count) { ,@($mode,$at) } }) + @(,@('dead',0)) + @(,@('refused',0))
    foreach ($case in $cases) {
        $found=Invoke-Case $action $case[0] $case[1]; $runs++
        if ($found) { $wrong["$($action.name): $found"]=@($wrong["$($action.name): $found"] | Where-Object { $_ }) + $(if ($case[1]) { "$($case[0]) at step $($case[1]) of $count ($($world.kind))" } else { "the new exit is $($case[0])" }) }
    }
}

# ---- DNS and the kill switch: whatever fails, what is in use is one whole thing, and what was said about it is true
$settings=@(
    @{name='DNS to another provider'; from='quad9'; to='cloudflare'}
    @{name='DNS from Obscura to a provider'; from=''; to='quad9'}
    @{name='DNS spread over providers'; from='quad9'; to='spread'}
    @{name='DNS back to Obscura'; from='quad9'; to='obscura'}
    @{name='Kill switch on'; kill='on'; vpn='connected'}
    @{name='Kill switch ready'; kill='on'; vpn='disconnected'}
    @{name='Kill switch off'; kill='off'; vpn='connected'}
    @{name='Disconnect with the kill switch on'; leave=$true; vpn='connected'}
    @{name='Disconnect after the service stopped'; leave=$true; vpn='disconnected'; stopped=$true}
)
function Invoke-SettingCase($Action,[string]$Mode,[int]$At) {
    $StateKey='state'; $NrptKey='nrpt'; $SettingsKey='user'; $TunnelDns='10.64.0.1'; $DnsTaskName='Obscura Custom DNS'; $DnsRelayFile='relayfile'; $DnsRelayAddress='127.0.0.54'; $DnsProxyCode='proxycode'; $DnsProxyProgram='proxyexe'; $RuleProgram='obscura'
    $p=$script:pc=@{steps=0;at=0;mode='none';kind='';seconds=0.0;reg=@{state=@{};nrpt=@{GenericDNSServers='100.64.0.1'};user=@{};relayfile=@{};obscura=@{}};doh=@{};task=$null;filters=0;vpn=$(if ($Action.vpn) { $Action.vpn } else { 'connected' });said=$null}
    # A step that Windows is asked to do quietly has no effect when it fails. Any other stops with an error.
    function Touch([string]$Kind,$Quiet) {
        $p=$script:pc; $p.steps++
        if ($p.steps -eq $p.at) { $p.kind=$Kind }
        if (($p.mode -eq 'once' -and $p.steps -eq $p.at) -or ($p.mode -eq 'lasting' -and $p.at -and $p.steps -ge $p.at -and $Kind -eq $p.kind)) { if ([string]$Quiet -eq 'SilentlyContinue') { return $false }; throw "Simulated: $Kind failed." }
        return $true
    }
    function New-TestClock { New-Object psobject | Add-Member -PassThru NoteProperty From $pc.seconds | Add-Member -PassThru ScriptProperty Elapsed { [timespan]::FromSeconds($script:pc.seconds-$this.From) } }
    function Start-Sleep { param($Seconds=0,$Milliseconds=0) $script:pc.seconds+=$Seconds+$Milliseconds/1000 }
    function Test-Path { param($Path,$LiteralPath) $pc.reg.ContainsKey("$Path$LiteralPath") }
    function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($pc.reg.ContainsKey($LiteralPath)) { [pscustomobject]$pc.reg[$LiteralPath] } }
    function Set-ItemProperty { param($LiteralPath,$Name,$Value,$ErrorAction) if (Touch "$LiteralPath setting" $ErrorAction) { $pc.reg[$LiteralPath][$Name]=$Value } }
    function Remove-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if (Touch 'clearing a setting' $ErrorAction) { foreach ($n in $Name) { $pc.reg[$LiteralPath].Remove($n) } } }
    function Get-Command { $true }
    function Get-DnsClientDohServerAddress { param($ServerAddress,$ErrorAction) if ($pc.doh[[string]$ServerAddress]) { [pscustomobject]$pc.doh[[string]$ServerAddress] } }
    function Add-DnsClientDohServerAddress { param($ServerAddress,$DohTemplate,$AllowFallbackToUdp,$AutoUpgrade,$ErrorAction) if (Touch 'encryption' $ErrorAction) { $pc.doh[$ServerAddress]=@{ServerAddress=$ServerAddress;DohTemplate=$DohTemplate;AutoUpgrade=$AutoUpgrade;AllowFallbackToUdp=$AllowFallbackToUdp} } }
    function Set-DnsClientDohServerAddress { param($ServerAddress,$DohTemplate,$AllowFallbackToUdp,$AutoUpgrade,$ErrorAction) if (Touch 'encryption' $ErrorAction) { $pc.doh[$ServerAddress]=@{ServerAddress=$ServerAddress;DohTemplate=$DohTemplate;AutoUpgrade=$AutoUpgrade;AllowFallbackToUdp=$AllowFallbackToUdp} } }
    function Remove-DnsClientDohServerAddress { param($ServerAddress,$ErrorAction) if (Touch 'removing encryption' $ErrorAction) { $pc.doh.Remove($ServerAddress) } }
    function Clear-DnsClientCache {}
    function Get-ScheduledTask { param($TaskName,$TaskPath,$ErrorAction) $pc.task }
    function Stop-ScheduledTask { param($TaskName,$ErrorAction) $null=Touch 'stopping the task' $ErrorAction }
    function Unregister-ScheduledTask { param($TaskName,$Confirm,$ErrorAction) if (Touch 'removing the task' $ErrorAction) { $pc.task=$null } }
    function Register-DnsKeeper($Script,$Description) { $null=Touch 'adding the task'; $pc.task=[pscustomobject]@{State='Running';Description=(ConvertTo-Json $Description -Compress -Depth 5)}; if ($Description.relay) { $pc.reg.nrpt.GenericDNSServers=@($Description.servers) -join ';' } }
    function Get-ObscuraAdapterDns { '100.64.0.1' }
    function Test-DnsWorks { $true }
    function Get-ObscuraState { $null=Touch 'status'; [pscustomobject]@{State=$pc.vpn} }
    function Sync-LanRoutes {}
    function Get-Service { [pscustomobject]@{Status=$(if ($Action.stopped) { 'Stopped' } else { 'Running' })} }
    function Invoke-ObscuraService($Command) { $null=Touch 'service'; if ($Action.stopped) { throw 'The Obscura VPN service is not responding.' }; $pc.vpn='disconnected' }
    function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { $null=Touch 'filters'; if (!$Rehearse) { $pc.filters=40 }; 40 }
    function Clear-KillSwitchFilters { $null=Touch 'clearing filters'; $pc.filters=0 }
    function Get-KillSwitchFilters { $pc.filters }
    function Write-Status($Stage,$Data) { $pc.said=$Data }
    if ($Action.from) { $null=Set-Dns (Resolve-DnsChoice @{provider=$Action.from}) }
    if ($Action.leave -or $Action.kill -eq 'off') { Save-KillSwitch $true $true; $p.filters=40 }
    $p.steps=0; $p.at=$At; $p.mode=$Mode; $why=''
    try { $null=if ($Action.leave) { Invoke-Disconnect } elseif ($Action.kill) { Invoke-KillSwitch $Action.kill $true } else { Invoke-DnsAction 'set' (ConvertTo-Json @{provider=$Action.to}) } } catch { $why=$_.Exception.Message }
    $p.at=0
    if ($Mode -eq 'none' -and $why) { return "failed without a reason: $why" }
    if ($Action.leave) {
        if (!$why) { if ($p.vpn -ne 'disconnected' -or $p.filters) { return "said it disconnected, but the VPN is $($p.vpn), filters: $($p.filters)" } }
        elseif ($p.filters -and $why -notmatch 'kill switch') { return "still blocks the internet, and only said: $why" }
        return
    }
    if ($Action.kill) {
        $on=(Get-KillSwitch).on
        if (!$why) { if ($on -ne ($Action.kill -eq 'on') -or [bool]$p.filters -ne ($on -and $p.vpn -eq 'connected')) { return "said it worked, but saved: $on, filters: $($p.filters)" }; return }
        if ($Action.kill -eq 'on') { if ($Mode -eq 'once' -and ($on -or $p.filters)) { return "did not turn on, but saved: $on, filters: $($p.filters)" } }
        elseif ($p.filters -and $why -notmatch 'still') { return "still blocks the internet, and only said: $why" }
        return
    }
    $config=Get-DnsTaskConfig; $rule=[string]$p.reg.nrpt.GenericDNSServers
    $own=!$config -and $rule -in '100.64.0.1','10.64.0.1'
    $whole=$own -or ($config -and $rule -eq (@($config.servers) -join ';') -and ($config.relay -or !@($config.servers | Where-Object { $p.doh[$_].DohTemplate -ne $config.template }).Count))
    if (!$why) {
        if ($Action.to -eq 'obscura') { if (!$own) { return "said Obscura's DNS is back, but uses $rule" } } elseif (!$whole -or $config.provider -ne $Action.to) { return "said $($Action.to) is set, but uses $rule with a task for: $($config.provider)" }
        return
    }
    if ($why -match 'own is back' -and !$own) { return "said Obscura's own DNS is back, but uses $rule" }
    if ($Mode -eq 'lasting') { return }
    if (!$whole) { return "left $rule half set up, and said: $why" }
    if ($own -and $Action.from -and $why -notmatch 'own is back') { return "dropped $($Action.from), and only said: $why" }
    if ($own -and $p.doh.Count) { return "left encryption settings behind for $(@($p.doh.Keys) -join ', ')" }
}
$settings=@($settings | Where-Object { $i++ % $parts -eq $turn-1 })
foreach ($action in $settings) {
    $found=Invoke-SettingCase $action 'none' 0; $runs++
    if ($found) { $wrong["$($action.name): $found"]=@('without any failure'); continue }
    $count=$pc.steps
    foreach ($mode in 'once','lasting') {
        foreach ($at in 1..$count) {
            $found=Invoke-SettingCase $action $mode $at; $runs++
            if ($found) { $wrong["$($action.name): $found"]=@($wrong["$($action.name): $found"] | Where-Object { $_ }) + "$mode at step $at of $count ($($pc.kind))" }
        }
    }
}
if ($wrong.Count) {
    foreach ($what in $wrong.Keys) { [Console]::WriteLine("  FAIL  $what`n        $(@($wrong[$what])[0..2] -join '; ')$(if (@($wrong[$what]).Count -gt 3) { " and $(@($wrong[$what]).Count-3) more" })") }
    throw "$($wrong.Count) problems in $runs runs"
}
[Console]::WriteLine("Failure checks passed: $($actions.Count+$settings.Count) actions, $runs runs")
