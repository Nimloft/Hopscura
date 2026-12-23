# What happens when something goes wrong halfway. Each action that moves the VPN runs once without trouble, to count its
# steps. Then it runs again for every step, with that step failing once, failing from then on, or Cancel pressed during it, also when
# nothing can be sent to Obscura after that.
# Afterwards you must be where the action says you are: at the new exit, back on the earlier connection with its rules, or
# told that going back did not work. Nothing on this PC changes: Obscura, the firewall, the registry and time are replaced.
#   -Tool  another Hopscura.cmd to check, such as one from before a fix
param([string]$Tool = (Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'))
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
function Get-ObscuraState {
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
    @{name='Exit test, first wins'; run=$test; ends='new-exit'}
    @{name='Exit test, last wins'; run=$test; ends='other-exit'}
    @{name='Exit test with strict rules'; run=$test; ends='other-exit'; from=$strictRules; strict=$true}
    @{name='Exit test while disconnected'; run=$test; ends='other-exit'; off=$true}
    @{name='New entry'; run={ Invoke-NewEntry }; ends='old-exit'; entry=$true}
    @{name='New entry from strict rules'; run={ Invoke-NewEntry }; ends='old-exit'; entry=$true; from=$strictRules}
)
function Invoke-Case($Action,[string]$Mode,[int]$At) {
    $rules=if ($Action.from) { $Action.from } else { $oldRules }
    $script:world=@{steps=0;at=$At;mode=$Mode;kind='';cancel=$false;seconds=0.0;lastWork=0;stage='';said='';next=$null;wait=0;registry=@{RelayPolicy=$rules};blocks=$oldBlocks.Split(',')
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
        # Too late to stop is fine only when nothing was left to do.
        if ($pressed -and $w.lastWork -ge $At) { return 'ignored Cancel' }
        return
    }
    if ($Mode -eq 'none') { return "failed without a reason: $why" }
    $admits=$why -match 'could not be put back|could not disconnect again|or go back to the old one'
    if ($Mode -eq 'cancel' -and !$gaveUp) { return "Cancel ended in an error: $why" }
    # A first connection that fails has nothing to go back to. Obscura may keep trying, and nothing is claimed.
    if ($Action.off -and $Action.run -eq $connect -and !$gaveUp) { return }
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
if ($wrong.Count) {
    foreach ($what in $wrong.Keys) { [Console]::WriteLine("  FAIL  $what`n        $(@($wrong[$what])[0..2] -join '; ')$(if (@($wrong[$what]).Count -gt 3) { " and $(@($wrong[$what]).Count-3) more" })") }
    throw "$($wrong.Count) problems in $runs runs"
}
[Console]::WriteLine("Failure checks passed: $($actions.Count) actions, $runs runs")
