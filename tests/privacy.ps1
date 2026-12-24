# The leak check's verdict, and what the logs keep: never who or where you are.
# The internet, Obscura and the registry are replaced, and files go to a temporary folder.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
$body=[scriptblock]::Create([IO.File]::ReadAllText((Join-Path $folder 'Hopscura.cmd')))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }

# ---- The leak check says "No leaks" only when everything was checked
& {
    $Admin=$true; $ObscuraInstalled=$true; $StatusFile=''
    function Read-Json($Url) { if ($Url -like '*dnsleak*') { @([pscustomobject]@{ip='1.2.3.4';mullvad_dns=$true;city='X';country='Y'}) } else { [pscustomobject]@{ip='1.2.3.4';mullvad_exit_ip=$true;city='X';country='Y'} } }
    function Resolve-DnsName {}
    function Start-Sleep {}
    function Get-ObscuraState { [pscustomobject]@{State='connected';Exit=@{id='x'}} }
    function Get-DnsClientNrptPolicy {}
    function Get-DnsProviderServers {}
    function Get-DnsTaskConfig {}
    function ConvertFrom-Json {}
    function Write-Host($Text) { $script:said+=$Text }
    function Write-Status {}
    foreach ($case in @('none',$true),@('vpn',$true),@('leak',$false),@('unknown',$false)) {
        $script:said=@(); $path=$case[0]
        function Get-Ipv6Path { $path }
        Invoke-LeakCheck
        Assert-True ([bool](@($script:said) -match '^No leaks') -eq $case[1]) "IPv6 '$path': $(@($script:said)[-1])"
    }
}
# From some exits the DNS test has seen no lookup, and its page is not found. The rest of the check still counts. Any other error does not pass for that.
& {
    $Admin=$true; $ObscuraInstalled=$true; $StatusFile='x'; $keep=$env:HOPSCURA_DECK_CHECK; $env:HOPSCURA_DECK_CHECK='1'
    function Invoke-WebRequest($Uri) { if ($Uri -like '*dnsleak*') { throw $broken }; [pscustomobject]@{RawContentStream=[IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes('{"ip":"1.2.3.4","mullvad_exit_ip":true}'))} }
    function Resolve-DnsName {}; function Start-Sleep {}; function Write-Host {}; function Write-Warning($Text) { $script:said=$Text }
    function Get-ObscuraState { [pscustomobject]@{State='connected';Exit=@{id='x1'}} }; function Get-KillSwitch { @{on=$false} }
    function Get-DnsClientNrptPolicy {}; function Get-DnsProviderServers {}; function Get-DnsTaskConfig {}; function Get-Ipv6Path { 'none' }
    function Write-Status($Stage,$Data) { $script:sent=$Data }
    try {
        $broken='The remote server returned an error: (404) Not Found.'; Invoke-LeakCheck
        Assert-True ($sent.mullvad -and !$sent.dnsOk -and $sent.checked -eq 0 -and $sent.connected -and $sent.exit -eq 'x1' -and $said -match '^DNS: no lookup reached') "Without the DNS test: $(ConvertTo-Json $sent -Compress) $said"
        $broken='The operation has timed out.'; $why=try { Invoke-LeakCheck; 'nothing' } catch { $_.Exception.Message }; Assert-True ($why -match 'timed out') "Another error: $why"
    } finally { $env:HOPSCURA_DECK_CHECK=$keep }
}
# A test site that does not answer at first is asked again, at most twice, and never when there is no IPv6.
& {
    function Start-Sleep {}; function Write-Host {}; function Test-Ipv6Route { $route }
    function Read-Ipv6Address { $script:asked++; if ($script:asked -eq $answers) { [pscustomobject]@{ip='::1';mullvad_exit_ip=$inside} } }
    foreach ($case in @($true,1,$true,'vpn',1),@($true,3,$true,'vpn',3),@($true,2,$false,'leak',2),@($true,9,$true,'unknown',3),@($false,1,$true,'none',0)) {
        $route=$case[0]; $answers=$case[1]; $inside=$case[2]; $script:asked=0; $path=Get-Ipv6Path
        Assert-True ($path -eq $case[3] -and $asked -eq $case[4]) "IPv6 gave $path after $asked tries, expected $($case[3]) after $($case[4])"
    }
    $script:asked=0; $answers=9; $route=$true
    function Test-Cancel { if ($asked) { throw [OperationCanceledException]::new('Cancelled.') } }
    $why=try { Get-Ipv6Path } catch { $_.Exception.Message }; Assert-True ($why -eq 'Cancelled.' -and $asked -eq 1) "Cancelling while it tries again: $why after $asked"
}
'Leak check verdict passed'

# ---- The log of a run: steps, numbers and error codes only
$temp=Join-Path ([IO.Path]::GetTempPath()) "HopscuraTest$([guid]::NewGuid().ToString('N'))"
$null=New-Item -ItemType Directory $temp
$keepLocal=$env:LOCALAPPDATA
try {
    $LogFile=Join-Path $temp 'run.log'; $StatusFile=''
    Write-Status 'start' @{text='SECRET'}
    Write-Status 'ping' @{round=2; of=5; ms=31.25; server='SECRET'; city='SECRET'; text='SECRET 192.0.2.7'; visit='SECRET'; connected=$true}
    Write-Status 'connected' @{relay='SECRET'; mode='set'; killError='SECRET'; dnsError=''}
    foreach ($i in 1..4) { Write-Status 'connecting' @{attempt=$i; exit='SECRET'} }
    Write-Status 'SECRET stage' @{}
    $log=[IO.File]::ReadAllText($LogFile)
    Assert-True ($log -notmatch 'SECRET|192') "The log kept something personal: $log"
    Assert-True ($log -match 'ping of=5|ping round=2 of=5 ms=31.25 connected=true' -and $log -match 'connected mode=set killError=true') "The log lost a step: $log"
    Assert-True (@($log -split "\r\n" -match 'connecting').Count -eq 1) 'The same step is repeated'
    # The place of an error has its type, code and lines, never its text.
    function Fail-Deep { throw [IO.IOException]::new('SECRET at C:\Users\SECRET') }
    foreach ($bad in { Fail-Deep },{ throw 'SECRET' },{ [Net.IPAddress]::Parse('SECRET') },{ Get-Item 'C:\SECRET\none' -ErrorAction Stop },{ throw [ComponentModel.Win32Exception]::new(5,'SECRET') }) {
        $place=try { & $bad } catch { Get-ErrorPlace $_ }
        Assert-True ($place -match '\A[A-Za-z]{1,80} 0x[0-9a-f]{8}( at [0-9]{1,6}(<[0-9]{1,6}){0,4})?\z') "Not the place of an error: $place"
    }
    Assert-True ($place -match '^WinException 0x00000005') "Wrong code: $place"

    # ---- What earlier versions wrote down goes when the new helper is installed
    $env:LOCALAPPDATA=$temp; $data=Join-Path $temp 'Hopscura'; $null=New-Item -ItemType Directory $data
    $AboutPattern='\A([0-9]{1,2}|[0-9]{2}:[0-9]{2})\z'
    [IO.File]::WriteAllText("$data\last-run.log",'Username: SECRET')
    [IO.File]::WriteAllText("$data\events.ndjson",(@('{"k":"connected","t":1,"why":"network","about":"SECRET","city":"Oslo"}','{"k":"connected","t":2,"why":"program","about":"SECRET.exe"}','{"k":"error","t":3,"why":"app","text":"SECRET 192.0.2.7"}',
        '{"k":"connected","t":4,"why":"rotate","about":"4","note":"SECRET"}','{"k":"connected","t":5,"why":"schedule","about":"08:30"}','{"k":"dns","t":6,"text":"DNS set to Quad9."}','broken SECRET') -join [string][char]10)+[char]10)
    Clear-OldLogs
    $events=@([IO.File]::ReadAllLines("$data\events.ndjson") | ForEach-Object { $_ | ConvertFrom-Json })
    Assert-True (![IO.File]::Exists("$data\last-run.log") -and [IO.File]::ReadAllText("$data\events.ndjson") -notmatch 'SECRET|192') 'Something personal from an earlier version stayed'
    Assert-True ($events.Count -eq 6 -and $events[0].city -eq 'Oslo' -and $events[3].about -eq '4' -and $events[4].about -eq '08:30' -and $events[5].text -eq 'DNS set to Quad9.') 'The timeline lost more than names'
    Clear-OldLogs
    Assert-True (@([IO.File]::ReadAllLines("$data\events.ndjson")).Count -eq 6) 'A second time changed the timeline'

    # ---- Whole runs of the helper that fail before anything about the VPN is touched
    $shell="$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\powershell.exe"
    foreach ($case in @('{"action":"connect","countries":"SECRET 192.0.2.7","why":"program","about":"SECRET.exe"}',''),@('{"action":"connect","profile":"SECRET name!","why":"schedule","about":"08:30"}','Invalid profile name.')) {
        [IO.File]::WriteAllText("$data\events.ndjson",''); [IO.File]::WriteAllText("$data\request.json",$case[0])
        & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $folder 'run.ps1') *> $null
        $log=[IO.File]::ReadAllText("$data\last-run.log"); $line=[IO.File]::ReadAllText("$data\events.ndjson")
        $user=[regex]::Escape($env:USERNAME); $pc=[regex]::Escape($env:COMPUTERNAME)
        Assert-True ("$log$line" -notmatch "SECRET|192\.0|$user|$pc") "A run kept something personal: $log$line"
        Assert-True ($log -match '\AHopscura [0-9.]+\r\naction connect\r\n' -and $log -match '(?m)^error RuntimeException 0x[0-9a-f]{8} at [0-9]+') "The log of a failed run is not useful: $log"
        # The timeline can be off on this PC. Otherwise it has the event, and a text only when it is a fixed one.
        if ($line) { $e=$line | ConvertFrom-Json; Assert-True ($e.k -eq 'error' -and [string]$e.text -eq $case[1]) "Wrong event: $line" }
    }
} finally { $env:LOCALAPPDATA=$keepLocal; Remove-Item -LiteralPath $temp -Recurse -Force }
'Log checks passed'
