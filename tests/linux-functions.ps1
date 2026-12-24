# The functions that replace Windows commands, on Linux itself. Run by tests/linux-install.sh after installing.
# The first argument is a folder to work in.
param([string]$Work,[string]$Tool='/usr/lib/hopscura/hopscura.ps1')
$ErrorActionPreference='Stop'
$ast=[Management.Automation.Language.Parser]::ParseFile($Tool,[ref]$null,[ref]$null)
foreach ($s in $ast.EndBlock.Statements) {
    if ($s -is [Management.Automation.Language.FunctionDefinitionAst] -or
        ($s -is [Management.Automation.Language.AssignmentStatementAst] -and $s.Left.Extent.Text -in '$OldZones','$DnsRelayAddress')) { . ([scriptblock]::Create($s.Extent.Text)) }
}
function Assert-Equal($Expected,$Actual,[string]$What) { if ("$Expected" -cne "$Actual") { throw "${What}: expected '$Expected', got '$Actual'" } }
$SettingsKey=Join-Path $Work 'values'; $null=[IO.Directory]::CreateDirectory($SettingsKey)
$ids='NextDnsProfile','NextDnsDevice','ControlDResolver','ControlDDevice'
foreach ($id in $ids) { Save-LocalValue $id 'abc123' }
Assert-Equal 'abc123' (Read-LocalText 'NextDnsProfile') 'a saved value'
Remove-ItemProperty -LiteralPath $SettingsKey -Name $ids -ErrorAction SilentlyContinue
Assert-Equal 0 @(Get-ChildItem -LiteralPath $SettingsKey).Count 'files after forgetting the IDs'
foreach ($z in @('Asia/Calcutta','IN'),@('Europe/Kiev','UA'),@('Iceland','IS'),@('UTC','')) { Assert-Equal $z[1] (Get-ZoneCountry $z[0]) "the country of $($z[0])" }
if ($IsLinux) { Assert-Equal 'IN' (Get-ZoneCountry 'Asia/Kolkata') 'the country of Asia/Kolkata, from the system list' }
$NrptKey=$Work; $path=$env:PATH; $env:PATH=$Work
try { Assert-Equal '' (Get-NrptServers) 'DNS without systemd-resolved' } finally { $env:PATH=$path }
'Functions checked'
