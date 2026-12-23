$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
foreach($name in 'Hopscura.cmd','run.ps1','setup.ps1','uninstall.ps1'){
    $errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText((Join-Path $root $name)),[ref]$null,[ref]$errors)
    if($errors){throw $errors[0]}
    if($name -eq 'Hopscura.cmd'){
        foreach($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Get-CountryViolation','Get-LiveRoute','Read-RoutePolicy','Get-RouteVerdict','Test-RelayCountry','Get-TunnelCounters','Get-LearnedOrder','Invoke-Monitor','Get-HopHosts','Get-EntryHost','Test-PublicAddress','Get-Health','Get-HealthReport','Add-HealthSample','Read-SlowLimits','Format-Health','Get-Median','Invoke-LeakCheck','Invoke-ConnectExit','Use-ProfileDns','Get-DnsProviderServers','Get-DnsTaskConfig','New-Automation','New-Ledger'},$false)){
            . ([scriptblock]::Create($fn.Extent.Text))
        }
    }
}
$rows=@(foreach($i in 1..3){[pscustomobject]@{Exit=@{ID="server$i"};Total=10+$i}})
$stats='{"server1":{"until":5000},"server2":{"avg":200,"count":3,"last":2000}}' | ConvertFrom-Json
$rank=@(Get-LearnedOrder $rows $stats 3000 | Sort-Object Score)
if ($rank.Count -ne 2 -or $rank[0].Exit.ID -ne 'server3'){throw 'history ranking failed'}
if (@(Get-LearnedOrder $rows $stats 6000).Count -ne 3){throw 'exclusion did not expire'}
$allSlow='{"server1":{"until":5000},"server2":{"until":5000},"server3":{"until":5000}}' | ConvertFrom-Json
if (@(Get-LearnedOrder $rows $allSlow 3000).Count -ne 3){throw 'no exit left when all were slow'}
if ((Get-Health @(30,32,31,95,96,98,94,93)) -ne 'slow'){throw 'slow detection'}
$stats=Get-TunnelCounters
if($stats) { "Adapter counters available: $($stats.BytesReceived -ge 0 -and $stats.BytesSent -ge 0)" }
$StateKey='HKCU:\Software\HopscuraTestMissing'
$SettingsKey=$StateKey
function Get-ObscuraState { [pscustomobject]@{State='connected';Exit=@{id='sample';provider_id='example';country_code='nl'};Relay=@{id='lon'}} }
function Get-TunnelSource { throw 'Simulated timeout' }
function Write-Status($stage,$data){$script:result=$data;throw 'finished'}
try{ Invoke-Monitor }catch{if($_.Exception.Message -ne 'finished'){throw}}
if (!$result.sampleAt -or $result.exit -ne 'sample' -or $null -ne $result.ms){throw 'monitor output'}
if ($result.slowPercent -ne 50 -or $result.slowExtraMs -ne 20 -or $result.health -ne 'ok' -or $result.ready -or $result.failedProbes -ne 1){throw 'monitor health output'}
function Complete-Connection { '' }
function Save-ObscuraTunnel {}
function Connect-ObscuraExit { return 'mock' }
function Format-ObscuraState { return 'mock' }
function Get-LastRelayRace {}
function Write-Status($stage,$data){ $script:reports[$stage] = ($data | ConvertTo-Json -Compress) }
foreach ($total in @($null,27)) {
    $reports=@{}
    Invoke-ConnectExit @{Total=$total; Exit=@{ID='mock';Server='mock';City='Amsterdam';Code='NL'}} *> $null
    foreach ($stage in 'connecting','connected') {
        $expected=if ($null -eq $total) { 'null' } else { '27' }
        if (!$reports[$stage].Contains('"ms":'+$expected)) { throw "Bad latency in $stage $($reports[$stage])" }
    }
}
'PowerShell checks passed'
