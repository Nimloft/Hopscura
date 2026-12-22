# Obscura settings tests. The service, registry and firewall are replaced, so nothing on this PC changes.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
$body=[scriptblock]::Create([IO.File]::ReadAllText((Join-Path $folder 'Hopscura.cmd')))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
function Assert-Rejected([scriptblock]$operation,$why) { try { $null=& $operation } catch { return $_.Exception.Message }; throw "Accepted: $why" }

$secret='1234567890123456'
$service=[pscustomobject]@{accountId=$secret; autoConnect=$false; featureFlagKeys=@('quicFramePadding','killSwitch','forceSmallMtu','tcpTlsTunnel','postQuantumTunnel')
    featureFlags=@{postQuantumTunnel=$true}; vpnStatus=[pscustomobject]@{connected=@{}}
    account=[pscustomobject]@{last_updated_sec=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); account_info=[pscustomobject]@{id=$secret; active=$true; current_expiry=1800000000; auto_renews=$null}}}
$sent=[Collections.Generic.List[string]]::new(); $order=[Collections.Generic.List[string]]::new(); $deaf=$false
function Invoke-ObscuraService($Command,[int]$TimeoutMs=0) {
    $name=@($Command.Keys)[0]; $script:sent.Add($name)
    switch ($name) {
        'getStatus' { return $service }
        'setFeatureFlag' { if (!$deaf) { $service.featureFlags[$Command[$name].flag]=$Command[$name].active } }
        'setAutoConnect' { $service.autoConnect=$Command[$name].enable }
        'apiGetAccountInfo' { throw 'offline' }
    }
}
$StateKey='HKLM:\SOFTWARE\HopscuraTestMissing'
function Reset-WireGuardKey { $null=Invoke-ObscuraService @{rotateWgKey=@{}} }
function Set-DnsState {}
function Write-Status($Stage,$Data) { $script:last=@{stage=$Stage; data=$Data} }

# What the app is given
$options=Get-ObscuraOptions $service
Assert-True ($options.quantum -and !$options.tcp -and $options.signedIn -and $options.active -and $options.until -eq 1800000000000 -and !$options.ContainsKey('renews')) 'Wrong options'
Assert-True ((ConvertTo-Json $options) -notmatch $secret) 'The account number reached the status file'
$old=[pscustomobject]@{accountId=$null; featureFlagKeys=@('tcpTlsTunnel'); featureFlags=$null; account=$null}
$options=Get-ObscuraOptions $old
Assert-True (!$options.signedIn -and $options.ContainsKey('tcp') -and !$options.ContainsKey('quantum') -and !$options.ContainsKey('until')) 'Older Obscura misread'

# Each switch
foreach ($pair in @('padding','quicFramePadding'),@('smallMtu','forceSmallMtu'),@('tcp','tcpTlsTunnel'),@('quantum','postQuantumTunnel')) {
    foreach ($on in $true,$false) {
        Invoke-ObscuraSetting $pair[0] $on 6>$null
        Assert-True ([bool]$service.featureFlags[$pair[1]] -eq $on -and $last.stage -eq 'obscura' -and $last.data.text -match "is $(if($on){'on'}else{'off'}).*Reconnect") "Switch $($pair[0]) $on"
    }
}
Invoke-ObscuraSetting 'autoConnect' $true 6>$null; Assert-True $service.autoConnect 'Auto-connect'
Invoke-ObscuraSetting 'rotateKey' $false 6>$null; Assert-True ($sent -contains 'rotateWgKey') 'Key rotation'
$deaf=$true; $null=Assert-Rejected { Invoke-ObscuraSetting 'tcp' $true } 'a change Obscura ignored'; $deaf=$false
$service.featureFlagKeys=@('tcpTlsTunnel')
Assert-True ((Assert-Rejected { Invoke-ObscuraSetting 'quantum' $true } 'a setting Obscura does not have') -match 'Update Obscura') 'Unclear message'
$null=Assert-Rejected { Invoke-ObscuraSetting 'killSwitch' $true } 'an unlisted setting'

# The subscription date: only when old, and not again within the hour
$sent.Clear(); Assert-True (!(Update-ObscuraAccount $service ([datetime]::MinValue)) -and !$sent.Count) 'Asked too early'
$service.account.last_updated_sec-=90000
Assert-True ((Update-ObscuraAccount $service ([datetime]::MinValue)) -and $sent.Count -eq 1) 'Did not ask, or failed when offline'
Assert-True (!(Update-ObscuraAccount $service (Get-Date))) 'Asked again at once'

# Reconnecting: every lookup and rule comes before the VPN goes down
$live=@{State='connected'; Exit=@{id='mullvad-nl-ams-wg-006'; provider_id='nl-ams-wg-006'; city_name='Amsterdam'; country_code='nl'}; TunnelArgs=@{exit=@{exit=@{id='mullvad-nl-ams-wg-006'}}}}
function Get-ObscuraState { $live }
function Read-RoutePolicy { @{strict=$strict; exitCountry='nl'} }
function Assert-StrictExit { $script:order.Add('check'); if ($refuse) { throw 'Strict mode blocked exit' } }
function Set-RelayPolicy { $script:order.Add('policy') }
function Set-ObscuraTunnel($Selector,[bool]$Active,[switch]$RankedExit) { $script:order.Add($(if ($Active) { "up:$($Selector.exit.id):$RankedExit" } else { 'down' })) }
function Wait-ObscuraDisconnected {}
function Wait-ObscuraConnected { $live }
function Format-ObscuraState {}
function Use-KillSwitch { $script:order.Add('kill'); '' }
$strict=$true; $refuse=$false
Invoke-ObscuraSetting 'reconnect' $false 6>$null
Assert-True (($order -join ',') -eq 'check,policy,down,up:mullvad-nl-ams-wg-006:True,kill') "Strict reconnect order: $order"
Assert-True ($last.stage -eq 'connected' -and $last.data.city -eq 'Amsterdam' -and $last.data.country -eq 'NL') 'Reconnect result'
$order.Clear(); $refuse=$true
$null=Assert-Rejected { Invoke-ObscuraSetting 'reconnect' $false } 'a refused strict reconnect'
Assert-True ($order -notcontains 'down') 'The VPN went down before the check'
$order.Clear(); $strict=$false
Invoke-ObscuraSetting 'reconnect' $false 6>$null
Assert-True (($order -join ',') -eq 'down,up:mullvad-nl-ams-wg-006:False,kill') "Reconnect order: $order"
$live.State='disconnected'; $null=Assert-Rejected { Invoke-ObscuraSetting 'reconnect' $false } 'a reconnect while disconnected'

# Real pipe reading with a time limit
$name="hopscura-test-$PID"
$server=[IO.Pipes.NamedPipeServerStream]::new($name,'InOut',1,'Byte','Asynchronous'); $client=[IO.Pipes.NamedPipeClientStream]::new('.',$name,'InOut','Asynchronous')
try {
    $client.Connect(2000); $server.WaitForConnection(); $null=$server.WriteAsync([byte[]](1,2,3),0,3)
    Assert-True (((Read-PipeBytes $client 3 1000) -join ',') -eq '1,2,3') 'Pipe data'
    $clock=[Diagnostics.Stopwatch]::StartNew(); $null=Assert-Rejected { Read-PipeBytes $client 1 300 } 'silence'
    Assert-True ($clock.ElapsedMilliseconds -lt 3000) 'Slow time limit'
} finally { $client.Dispose(); $server.Dispose() }
$run=[IO.File]::ReadAllText((Join-Path $folder 'run.ps1'))
$inRun=[regex]::Match($run,"notin ('padding'[^)]*)\)").Groups[1].Value; $inTool=[regex]::Match($body.ToString(),"ValidateSet\('',('padding'[^)]*)\)").Groups[1].Value
Assert-True ($inRun -and $inRun -eq $inTool) 'run.ps1 and Hopscura.cmd accept different settings'
Write-Host 'Obscura settings checks passed'
