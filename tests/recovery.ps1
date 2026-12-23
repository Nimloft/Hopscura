# Putting the VPN back after a failed exit test, and what the administrator scripts trust.
# Obscura, the registry and the firewall are replaced, so nothing on this PC changes. The folder check uses a temporary folder.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
$source=[IO.File]::ReadAllText((Join-Path $folder 'Hopscura.cmd'))
$body=[scriptblock]::Create($source)
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }

# ---- A failed exit test. The server list can be read before the test and not after it, as when the network fails.
$StateKey='HKLM:\fake'; $ObscuraApi='api'; $RuleName='rule'; $Rounds=1; $SpeedMB=0; $PerVisit=5
function Test-Path { $true }
function Set-ItemProperty { param($LiteralPath,$Name,$Value) if ($Name -eq 'RelayPolicy') { $script:policy=$Value | ConvertFrom-Json } }
function Read-RoutePolicy { $policy }
function Get-NetFirewallRule { param($Name,$PolicyStore,$ErrorAction) if ($script:rule) { 'rule' } }
function Get-NetFirewallAddressFilter { param([Parameter(ValueFromPipeline)]$Rule) process { [pscustomobject]@{RemoteAddress=$script:rule} } }
function Set-RelayRule([string[]]$Addresses) { if ($refuse) { throw 'Windows Firewall is off' }; $script:rule=$Addresses }
function Read-Json { if ($offline) { throw 'offline' }; [pscustomobject]@{exits=@([pscustomobject]@{id='mullvad-nl-old'; country_code='nl'})} }
function Get-ObscuraState { [pscustomobject]@{State='connected'; Exit=[pscustomobject]@{id='mullvad-nl-old'}; Relay=[pscustomobject]@{id='AMS-001'}
    TunnelArgs=[pscustomobject]@{exit=[pscustomobject]@{exit=[pscustomobject]@{id='mullvad-nl-old'}}}} }
function Invoke-ObscuraService($Command) { $script:sent+=$Command.setTunnelArgs }
function Wait-ObscuraConnected { $script:checkedWith=$Policy; 'state' }
# The test connection changes the rules, then the network fails.
function Connect-ObscuraExit { $script:policy=$testPolicy; if (!$refuse) { $script:rule=@('9.9.9.9') }; $script:offline=$true; throw 'could not connect' }
function Update-WireGuardKey {}; function Close-OutsideConnection {}; function Format-ObscuraState { '' }
function Write-Status {}; function Write-Host {}; function Write-Warning { $script:warned+=@($args) }
$rows=@([pscustomobject]@{Exit=[pscustomobject]@{ID='mullvad-nl-new'; Server='nl-new'; City='Amsterdam'; Code='nl'}})
$testPolicy=[pscustomobject]@{only='FR'; exclude=''; relay=''; split=$false; strict=$false; exitCountry=''}
foreach ($case in 'none','rules','strict','refused') {
    $before=[pscustomobject]@{only=$(if ($case -ne 'none') { 'DE' } else { '' }); exclude=''; relay=''; split=$false; strict=($case -eq 'strict'); exitCountry='nl'}
    $policy=$before; $rule=$(if ($case -ne 'none') { @('1.1.1.1','2.2.2.2') }); $sent=@(); $warned=@(); $offline=$false; $refuse=$case -eq 'refused'; $RelayReady=$false; $checkedWith=$null
    $message=''; try { Invoke-ExitTest $rows } catch { $message=$_.Exception.Message }
    Assert-True ($message -eq 'No exit could be measured.') "${case}: hid why the test failed: $message"
    Assert-True ($sent.Count -eq 1 -and $sent[0].active -and $sent[0].args.exit.exit.id -eq 'mullvad-nl-old') "${case}: the previous connection was not restored"
    Assert-True ($checkedWith.only -eq $before.only) "${case}: the first hop is not checked against the saved rules"
    if ($case -ne 'refused') { Assert-True ($policy.only -eq $before.only -and "$rule" -eq $(if ($case -eq 'none') { '' } else { '1.1.1.1 2.2.2.2' })) "${case}: the first-hop rules were not restored" }
    else { Assert-True ("$warned" -match 'first-hop rules') 'Did not say that the rules could not be restored' }
}

# ---- Cancelling while Obscura connects: stop waiting, and put the connection and its rules back.
foreach ($name in 'Wait-ObscuraConnected','Connect-ObscuraExit','Restore-ObscuraTunnel') {
    . ([scriptblock]::Create($body.Ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name},$true).Extent.Text))
}
function Start-Sleep {}
function Get-Item { @{LastWriteTime=(Get-Date)} }
function Test-Relay { $true }
# Obscura never reaches the new exit. The cancel file appears after the request, so the first check has passed.
function Invoke-ObscuraService($Command) {
    $script:sent+=$Command.setTunnelArgs
    if ($script:sent.Count -eq 1) { $script:policy=$testPolicy; $script:rule=@('9.9.9.9'); $script:cancelled=$true }
}
function Test-Path { param($Path,$LiteralPath) if ($LiteralPath -eq 'cancel') { $cancelled } else { $true } }
$CancelFile='cancel'
foreach ($case in 'direct','test') {
    $before=[pscustomobject]@{only='DE'; exclude=''; relay=''; split=$false; strict=$false; exitCountry='nl'}
    $policy=$before; $rule=@('1.1.1.1','2.2.2.2'); $sent=@(); $warned=@(); $offline=$false; $refuse=$false; $cancelled=$false; $RelayReady=$true
    $clock=[Diagnostics.Stopwatch]::StartNew(); $why=$null
    try { if ($case -eq 'direct') { Invoke-ConnectExit $rows[0] } else { Invoke-ExitTest $rows } } catch { $why=$_.Exception }
    Assert-True ($why -is [OperationCanceledException] -and $clock.Elapsed.TotalSeconds -lt 20) "${case}: not cancelled: $why"
    Assert-True ($sent.Count -eq 2 -and $sent[0].args.exit.exit.id -eq 'mullvad-nl-new' -and $sent[1].active -and $sent[1].args.exit.exit.id -eq 'mullvad-nl-old') "${case}: the previous connection was not restored"
    Assert-True ($policy.only -eq 'DE' -and "$rule" -eq '1.1.1.1 2.2.2.2') "${case}: the first-hop rules were not restored"
    Assert-True ("$warned" -notmatch 'Could not') "${case}: $warned"
}
$CancelFile=''
Remove-Item Function:Test-Path,Function:Write-Host,Function:Start-Sleep,Function:Get-Item

# ---- Administrator scripts load modules and curl settings only from Windows
$temp=Join-Path ([IO.Path]::GetTempPath()) "hopscura-$([guid]::NewGuid().ToString('N'))"
$keepModules=$env:PSModulePath; $keepRoot=$env:SystemRoot; $keepWindir=$env:windir
try {
    $null=New-Item -ItemType Directory "$temp\NetTCPIP"
    foreach ($name in 'Hopscura.cmd','run.ps1','setup.ps1','uninstall.ps1') {
        $ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $folder $name),[ref]$null,[ref]$null)
        $lines=@($ast.EndBlock.Statements | Select-Object -First 3 | ForEach-Object { $_.Extent.Text })
        Assert-True ($lines[2] -match '^\$env:PSModulePath = ') "${name}: modules must be limited before anything else runs"
        $env:PSModulePath="$temp;$keepModules"; $env:SystemRoot=$temp
        . ([scriptblock]::Create($lines -join "`n"))
        Assert-True ($env:SystemRoot -eq $keepRoot -and $env:PSModulePath -notlike "*$temp*") "${name}: still uses the user's folders"
        foreach ($path in $env:PSModulePath -split ';') { Assert-True ($path -like "$PSHOME*" -or $path -like "$keepRoot\*") "${name}: loads modules from $path" }
        foreach ($module in 'NetTCPIP','NetSecurity','ScheduledTasks','DnsClient') { Assert-True (Get-Module -ListAvailable $module) "${name}: $module is not found" }
    }
} finally { $env:PSModulePath=$keepModules; $env:SystemRoot=$keepRoot; $env:windir=$keepWindir; Remove-Item -LiteralPath $temp -Recurse -Force }
foreach ($call in [regex]::Matches($source,'& (?:\$curl|"\$env:SystemRoot\\System32\\curl\.exe") (\S+)')) { Assert-True ($call.Groups[1].Value -ceq '-q') "curl reads the user's settings: $($call.Value)" }

# ---- The setup folder keeps no access that someone gave themselves earlier
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $folder 'setup.ps1'),[ref]$null,[ref]$null)
$fn=$ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Lock-Folder'},$true)
Assert-True $fn 'setup.ps1 does not lock its folder'
. ([scriptblock]::Create($fn.Extent.Text))
$icacls=Join-Path $env:SystemRoot 'System32\icacls.exe'
$null=New-Item -ItemType Directory $temp
try {
    & $icacls $temp /grant '*S-1-5-11:(OI)(CI)M' /Q | Out-Null
    Lock-Folder $temp
    $acl=Get-Acl -LiteralPath $temp
    $who=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | ForEach-Object { "$($_.IdentityReference) $($_.IsInherited)" } | Sort-Object)
    Assert-True (($who -join ',') -eq 'S-1-5-18 False,S-1-5-32-544 False,S-1-5-32-545 False') "Unexpected access: $($who -join ', ')"
} finally { & $icacls $temp /reset /Q | Out-Null; Remove-Item -LiteralPath $temp -Recurse -Force }
'Recovery and setup checks passed'
