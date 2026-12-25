$ErrorActionPreference='Stop'
# Lifting the block also makes Windows forget the lookups that failed during it. That may fail, the block is gone.
& {
    $code=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'))
    $fn=[scriptblock]::Create($code).Ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Clear-KillSwitchFilters'},$true)
    $order=[Collections.Generic.List[string]]::new()
    function Initialize-KillSwitch {}
    function Lift { $order.Add('lift') }
    function Clear-DnsClientCache { [CmdletBinding()]param() $order.Add('forget'); throw 'refused' }
    . ([scriptblock]::Create($fn.Extent.Text.Replace('[HopscuraGate]::Clear()','Lift')))
    Clear-KillSwitchFilters
    if ("$order" -ne 'lift forget') { throw "Lifting the block: $order" }
}
$file=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'
$body=[scriptblock]::Create([IO.File]::ReadAllText($file))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    . ([scriptblock]::Create($fn.Extent.Text))
}
function Assert-True($value,$why) { if (!$value) { throw $why } }
function Assert-Rejected([scriptblock]$operation) {
    try { & $operation } catch { return }
    throw "Expected failure: $operation"
}
$base=New-RelayPolicy 'BE,NL' 'US'
$rules=New-ConnectionPolicy $base 'NL' $true $true
Assert-True ($rules.only -eq 'BE' -and $rules.exclude -eq 'US,NL') 'Separation lost base restrictions'
$next=New-ConnectionPolicy (Get-BasePolicy $rules) 'BE' $true $true
Assert-True ($next.only -eq 'NL' -and $next.exclude -eq 'US,BE') 'Old exit country leaked into next filter'
Assert-Rejected { New-ConnectionPolicy (New-RelayPolicy 'BE' '') 'BE' $true $false }
$state=@{State='connected';Relay=@{id='BRU-001';country_code='be'};Exit=@{id='exit-nl';provider_id='nl-server';country_code='nl'};Transport='quic'}
Assert-True (!(Get-CountryViolation $state $rules)) 'Valid route rejected'
$state.Exit.country_code='de'
Assert-True ((Get-CountryViolation $state $rules) -eq 'Exit country mismatch') 'Drift undetected'
$state.Exit.country_code='be'
Assert-True ((Get-CountryViolation $state $rules) -eq 'Same country') 'Same country undetected'
$state.Exit.country_code='nl'
$sample=New-RouteSample $state @(20,28,$null,24)
Assert-True ($sample.ms -eq 24 -and $sample.jitter -eq 6 -and $sample.failed -eq 1) 'Bad measured route'
$timeout=New-RouteSample $state (,$null)
Assert-True ($null -eq $timeout.ms -and $timeout.failed -eq 1) 'Timeout misreported'
$bindings=@(@{network='Work';profile='EU'},@{network='Other';profile='invalid name'})
Assert-True ((Get-NetworkBinding 'Work' $bindings) -eq 'EU') 'Exact network did not select profile'
Assert-True (!(Get-NetworkBinding 'work' $bindings) -and !(Get-NetworkBinding 'Other' $bindings)) 'Untrusted binding'

# Exercise the command and monitor paths without contacting Obscura, Windows Firewall or real networks.
function Get-ObscuraState { $state }
function Read-RoutePolicy { $rules }
function Set-RelayPolicy($Policy){ $script:applied=$Policy }
function Set-ObscuraTunnel($Selector,[bool]$Active) { $script:log+= $Active; if($Active){$state.Exit.id=$Selector.exit.id} }
function Wait-ObscuraDisconnected {}
function Get-TunnelSource { 'mock' }
function Start-Sleep {}
function Get-LastRelayRace {}
function Read-TunnelSample {
    $value=@{'exit-nl'=35;'other'=18;'third'=52}[$state.Exit.id]
    [pscustomobject]@{Ms=$value;Loc='nl'}
}
function Write-Status($Stage,$Data){$script:reports[$Stage]=$Data}
function Add-RouteSample($Sample){$script:measures+=$Sample}
function Add-Benchmark($Sample){$script:measures+=$Sample}
function Get-Item { @{LastWriteTime=(Get-Date)} }
function Get-ScheduledTask { @{State='Ready'} }
function Get-NetworkName { 'Work' }
function Read-LocalList($Name){if($Name -eq 'Networks'){$bindings}}
function Request-NetworkProfile($Name){$script:networkJobs+=$Name;return $true}
function Get-TunnelCounters {}
function Complete-Connection { '' }
function Test-JobRunning { $script:jobs }
function Save-Ledger {}
function Get-KillSwitch { @{on=$killOn} }
function Get-KillSwitchState($Vpn) { if ($held) { if ($Vpn -eq 'connected') { 'on' } else { 'blocking' } } elseif ($killOn) { 'ready' } else { 'off' } }
function Use-KillSwitch { $script:held=$true; '' }
function Clear-KillSwitchFilters { $script:held=$false }
function Get-LanAccess { $lanOn }
function Sync-LanRoutes([bool]$Connected) { $script:lan+=$Connected }
function Update-WireGuardKey([switch]$Idle) { $script:keys+=[bool]$Idle }
function Close-OutsideConnection { $script:closes++ }
$lanOn=$false; $lan=@(); $keys=@()
$jobs=$false; $killOn=$false; $held=$false
$SettingsKey='HKCU:\Software\HopscuraTestMissing'
$log=@();$reports=@{};$measures=@();$networkJobs=@()
$Policy=$base; [switch]$SeparateCountries=$true; [switch]$StrictCountries=$true
function Read-Json { @{exits=@(foreach ($id in 'exit-nl','other','third','fourth') { @{id=$id;country_code='nl'} })} }
Assert-Rejected { Connect-ObscuraExit 'exit-nl' 'DE' }
Assert-Rejected { Connect-ObscuraExit 'missing' 'NL' }
Assert-True (!$log.Count -and !$applied) 'Invalid strict exit changed the tunnel or policy'
$null=Connect-ObscuraExit 'exit-nl' 'NL'
Assert-True ($applied.split -and $applied.strict -and $applied.only -eq 'BE' -and $log[0] -eq $false -and $log[1] -eq $true) 'Failed to re-race'
$rows=@(foreach($id in 'exit-nl','other','third','fourth'){[pscustomobject]@{Exit=@{ID=$id;Code='NL';Server=$id;City='Test'}}})
$CompareRoutes=$true
Invoke-ExitTest $rows *> $null
Assert-True ($measures.Count -eq 3 -and $reports.connected.exit -eq 'other' -and $measures[0].attempts -eq 5) 'Three-route winner incorrect'
$state.Relay.country_code='nl'
$HeartbeatFile='fake'; $StatusFile='fake'; $log=@()
function Write-Status($Stage,$Data){$script:result=$Data;throw 'end monitor'}
function Start-Sleep {throw 'end monitor'}
try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
Assert-True ($log.Count -eq 1 -and !$log[0] -and $result.blocked -eq 'Entry mismatch') 'Strict monitor did not disconnect'
'Feature checks passed'

# Monitor the same network over several polls. Only one job may be queued.
$state.Relay.country_code='be'
$script:ticks=0; $script:clock=[datetime]'2026-01-01'
function Get-Date { $script:clock }
function Get-Item { @{LastWriteTime=$script:clock} }
function Get-TunnelSource { throw 'No adapter in test' }
function Write-Status($Stage,$Data) {
    $script:ticks++
    if ($script:ticks -eq 4) { throw 'end monitor' }
}
function Start-Sleep { $script:clock=$script:clock.AddSeconds(12) }
try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
Assert-True ($networkJobs.Count -eq 1 -and $networkJobs[0] -eq 'EU') 'Recurring network job or missed transition'
# The linked profile gets another name while this PC is on its network: the connection stays. Another profile is a new job.
& {
    $ProfileKey='HKCU:\fake\Profiles'; $script:named=@{EU=1;Other=1}; $script:renamed=@(); $script:networkJobs=@(); $script:ticks=0; $keep=$script:bindings
    function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($LiteralPath -eq $ProfileKey -and $script:named.ContainsKey($Name)) { [pscustomobject]@{$Name='{}'} } }
    function Read-LocalList($Name) { if ($Name -eq 'Networks') { $script:bindings } elseif ($Name -eq 'Renamed') { $script:renamed } }
    function Write-Status($Stage,$Data) {
        $script:ticks++
        if ($script:ticks -eq 3) { $script:named=@{Europe=1;Other=1}; $script:renamed=@(@{from='EU';to='Europe'}) }      # The link still has the old name for a moment.
        if ($script:ticks -eq 5) { $script:bindings=@(@{network='Work';profile='Europe'}); $script:before=$script:networkJobs.Count }
        if ($script:ticks -eq 8) { $script:after=$script:networkJobs.Count; $script:bindings=@(@{network='Work';profile='Other'}) }
        if ($script:ticks -eq 11) { throw 'end monitor' }
    }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True ($before -eq 1 -and $after -eq 1) "Renaming a linked profile reconnected: $networkJobs"
    Assert-True ($networkJobs.Count -eq 2 -and $networkJobs[1] -eq 'Other') "Another profile for the network was ignored: $networkJobs"
    $script:bindings=$keep
}
# From one linked network to another and back: each gets its own profile, once.
& {
    $script:networkJobs=@(); $script:ticks=0; $script:place='Work'; $keep=$script:bindings
    $script:bindings=@(@{network='Work';profile='EU'},@{network='Cafe';profile='Abroad'},@{network='Home';profile='EU'})
    function Get-NetworkName { $script:place }
    function Write-Status($Stage,$Data) { $script:ticks++; if ($script:ticks -eq 4) { $script:place='Cafe' }; if ($script:ticks -eq 8) { $script:place='Home' }; if ($script:ticks -eq 12) { throw 'end monitor' } }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True (($networkJobs -join ',') -eq 'EU,Abroad,EU') "Moving between linked networks: $networkJobs"
    $script:bindings=$keep
}
# A linked network that is not trusted either: the monitor hands it to the guard with the linked profile, with and without an answer from Obscura.
& {
    $script:guarded=@(); $was=$state.State; $state.State='disconnected'
    function Update-NetworkGuard($Auto,$Network,$State,$Service,$Now,$Binding) { $script:guarded+="$Network>$Binding" }
    foreach ($silent in $false,$true) {
        $script:ticks=0
        if ($silent) { function Get-ObscuraState { throw 'silent' }; function Get-Service {} }
        function Write-Status($Stage,$Data) { if (++$script:ticks -eq 3) { throw 'end monitor' } }
        try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
        Assert-True ($guarded.Count -and !@($guarded | Where-Object { $_ -ne 'Work>EU' }).Count) "A linked network that is not trusted is left alone when connecting fails: $guarded"
        $script:guarded=@()
    }
    $state.State=$was
}
# After the rename, another profile takes the old name. The link is still the same profile, so the connection stays.
& {
    $ProfileKey='HKCU:\fake\Profiles'; $script:named=@{EU=1}; $script:renamed=@(); $script:networkJobs=@(); $script:ticks=0; $keep=$script:bindings; $script:sent=@()
    function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($LiteralPath -eq $ProfileKey -and $script:named.ContainsKey($Name)) { [pscustomobject]@{$Name='{}'} } }
    function Read-LocalList($Name) { if ($Name -eq 'Networks') { $script:bindings } elseif ($Name -eq 'Renamed') { $script:renamed } }
    function Write-Status($Stage,$Data) {
        $script:ticks++; $script:sent+=,@($Data.renamed | ForEach-Object { $_.from })
        if ($script:ticks -eq 3) { $script:named=@{Europe=1}; $script:renamed=@(@{from='EU';to='Europe'},@{from='Lost';to='Nowhere'}); $script:bindings=@(@{network='Work';profile='Europe'}) }
        if ($script:ticks -eq 6) { $script:named=@{Europe=1;EU=1} }                         # Saved in the terminal, which leaves the list as it is.
        if ($script:ticks -eq 9) { throw 'end monitor' }
    }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True ($networkJobs.Count -eq 1) "A new profile with the old name reconnected: $networkJobs"
    Assert-True (($sent[4] -join ',') -eq 'EU' -and !$sent[8].Count) "Keys are told: after the rename '$($sent[4])', with a profile of that name '$($sent[8])'"
    $script:bindings=$keep
}
# The monitor starts the kill switch with a connection, keeps it when the VPN drops, and drops filters nobody asked for.
function Start-Sleep {}
foreach ($case in @{on=$true;job=$false;vpn='connected';had=$false;want='on'},@{on=$true;job=$true;vpn='connected';had=$false;want='ready'},
    @{on=$true;job=$false;vpn='connecting';had=$true;want='blocking'},@{on=$true;job=$false;vpn='disconnected';had=$false;want='ready'},@{on=$false;job=$false;vpn='connected';had=$true;want='off'}) {
    $killOn=$case.on; $jobs=$case.job; $held=$case.had; $state.State=$case.vpn; $result=$null
    function Write-Status($Stage,$Data) { $script:result=$Data; throw 'end monitor' }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True ($result.killSwitch -eq $case.want) "Kill switch $($result.killSwitch), expected $($case.want)"
}
$state.State='connected'; $killOn=$false; $jobs=$false; $held=$false
'Kill switch monitor checks passed'

# The port comes from the log. It counts only for the relay in use, and the large file is not read for ever.
function Get-Date { $script:clock }
foreach ($case in @{port=53;relay=$state.Relay.id;job=$false;want=53;reads=1},@{port=53;relay='OLD-001';job=$false;want=$null;reads=10},@{port=53;relay=$state.Relay.id;job=$true;want=$null;reads=0}) {
    $jobs=$case.job; $script:ticks=0; $script:reads=0; $lan=@(); $keys=@(); $lanOn=$false
    function Get-LastRelayRace { $script:reads++; [pscustomobject]@{Chosen=$case.relay; Port=$case.port} }
    function Write-Status($Stage,$Data) { $script:result=$Data; if (++$script:ticks -eq 14) { throw 'end monitor' } }
    function Start-Sleep { $script:clock=$script:clock.AddSeconds(12) }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True ($result.port -eq $case.want -and $reads -eq $case.reads) "Port $($result.port) after $reads reads, expected $($case.want) after $($case.reads)"
    if ($case.job) { Assert-True (!$lan.Count -and !$keys.Count) 'The monitor changed routes or the key during a job' }
    else { Assert-True ($lan.Count -eq 1 -and $lan[0] -and $keys.Count -gt 1 -and $keys -notcontains $false) 'Old routes are cleared once while off, and the key check is the idle one' }
}
$lanOn=$true; $lan=@(); $jobs=$false; $script:ticks=0
try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
Assert-True ($lan.Count -gt 1) 'Local routes do not follow the PC'
$lanOn=$false
# The port of the last connection stays until a newer choice is logged. The 15 seconds after a job do not delay it.
$script:ticks=0; $script:grace=0; $script:asked=@(); $script:ports=@()
function Test-JobRunning([switch]$Now) { if ($Now) { $script:ticks -in 2,3 } else { $script:ticks -ge 2 } }
function Get-LastRelayRace([datetime]$Since) { $script:asked+=$Since; [pscustomobject]@{Chosen=$state.Relay.id; Port=$(if ($script:ticks -lt 4) { 443 } else { 53 })} }
function Write-Status($Stage,$Data) { $script:ports+=$Data.port; if (++$script:ticks -eq 7) { throw 'end monitor' } }
try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
Assert-True (($ports -join ',') -eq '443,443,443,443,53,53,53' -and $asked[0] -eq [datetime]::MinValue -and $asked[-1] -gt [datetime]'2026-01-01') "Ports: $ports asked: $asked"
# Old connections are closed when the monitor sees the VPN come up by itself, not when it starts or while a job runs.
foreach ($case in @{seq='connected','connected';job=$false;want=0},@{seq='connecting','connected','connected';job=$false;want=1},@{seq='disconnected','connected';job=$true;want=0}) {
    $script:ticks=0; $script:closes=0; $jobs=$case.job; $state.State=$case.seq[0]
    function Test-JobRunning { $jobs }
    function Write-Status($Stage,$Data) { if (++$script:ticks -ge $case.seq.Count) { throw 'end monitor' }; $state.State=$case.seq[$script:ticks] }
    try { Invoke-Monitor }catch{if($_.Exception.Message -ne 'end monitor'){throw}}
    Assert-True ($closes -eq $case.want) "Closed $closes times for $($case.seq)"
}
$state.State='connected'; $jobs=$false
'Port and local network monitor checks passed'
function Get-NetFirewallRule { @{Enabled='True';Action='Block';Direction='Outbound'} }
function Get-NetFirewallApplicationFilter { @{Program='test-program'} }
function Get-NetFirewallAddressFilter { @{RemoteAddress=@('8.8.8.8')} }
function Read-Json { @(@{id='sample';ip_v4='8.8.8.8';country_code='nl'},@{id='stale';ip_v4='1.1.1.1';country_code='us'}) }
function Save-LocalValue($Name,$Value) { $script:report=$Value | ConvertFrom-Json }
$RuleProgram='test-program'
Get-FirewallReport *> $null
Assert-True ($report.enabled -and $report.blocked.Count -eq 2 -and !$report.blocked[1].listed) 'Failed to identify missing block'
'Monitor and firewall checks passed'

# "Find a new exit" skips the current exit and recent ones, but never runs out of choices.
$Control=$true
$state.Exit.provider_id='a'
$recent=[DateTimeOffset]::Now.AddMinutes(-5).ToUnixTimeMilliseconds();$old=[DateTimeOffset]::Now.AddMinutes(-45).ToUnixTimeMilliseconds()
$samples=@(@{time=$recent;exit='b'},@{time=$old;exit='c'})
function Read-LocalList { $samples }
$four=@('a','b','c','d' | ForEach-Object { [pscustomobject]@{Server=$_} })
Assert-True (((Select-NewExit $four).Server -join '') -eq 'cd') 'Recent exits were offered as new'
Assert-True (((Select-NewExit $four[0..1]).Server -join '') -eq 'b') 'The current exit was offered as new'
Assert-True (((Select-NewExit $four[0..0]).Server -join '') -eq 'a') 'The only exit was dropped'
$samples=@(@{time=$recent;exit='b'},@{time=$recent-60000;exit='c'},@{time=$recent-120000;exit='d'},@{time=$recent-600000;exit='b'})
Assert-True (((Select-NewExit $four).Server -join '') -eq 'dcb') 'All used: longest ago first'
$SameCity=$true
Assert-True (((Select-NewExit $four).Server -join '') -eq 'd') 'Same city must take the one used longest ago'
$samples=@($samples | Where-Object { $_.exit -ne 'c' })
Assert-True (((Select-NewExit $four).Server -join '') -eq 'c') 'An unused server comes first'
$SameCity=$false
'New exit checks passed'
