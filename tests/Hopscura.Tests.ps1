# Tests for Hopscura.cmd. Nothing to install: runs in Windows PowerShell 5.1 or PowerShell 7.
#   powershell -ExecutionPolicy Bypass -File .\tests\Hopscura.Tests.ps1
# Loads only the functions under test from the tool (its main code, which talks to Obscura, never runs).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$toolPath = Join-Path $root 'com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'
$text = [IO.File]::ReadAllText($toolPath)
$script:failed = 0
$script:passed = 0

function Test([string]$Name,[scriptblock]$Body) {
    try { & $Body; $script:passed++; Write-Host "  ok    $Name" -ForegroundColor Green }
    catch { $script:failed++; Write-Host "  FAIL  $Name`n        $($_.Exception.Message)" -ForegroundColor Red }
}
function Assert-Equal($Expected,$Actual,[string]$What = 'value') {
    if ("$Expected" -ne "$Actual") { throw "$What`: expected '$Expected', got '$Actual'" }
}
function Assert-True($Value,[string]$What) { if (!$Value) { throw "expected true: $What" } }
function Assert-Throws([scriptblock]$Body,[string]$What) {
    $threw = $false
    try { & $Body } catch { $threw = $true }
    if (!$threw) { throw "expected an error: $What" }
}

# --- load functions ----------------------------------------------------------------------------
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseInput($text,[ref]$null,[ref]$errors)
$wanted = 'Test-PublicAddress','Get-CountryRegion','Get-CountryName','Get-Median','Get-DistanceKm','Get-Health','Get-HealthReport','Add-HealthSample','Format-Health','Read-SlowLimits','Copy-RegistryTree','Move-RegistryTree','ConvertTo-CountrySet','Read-Catalog','Write-WholeFile'
foreach ($f in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
    if ($f.Name -in $wanted) { . ([ScriptBlock]::Create($f.Extent.Text)) }
}

Write-Host 'Hopscura.cmd'
Test 'parses without errors' { Assert-Equal 0 $errors.Count 'parse errors' }
Test 'keeps Windows line endings and the batch header' {
    Assert-True ($text.StartsWith("<# :`r`n")) 'starts with the batch/PowerShell header'
    Assert-True (!($text -match "[^`r]`n")) 'every line ends with CRLF'
}
Test 'is what the files in engine make' { $null = & (Join-Path $root 'tools/engine.ps1') -Check }
Test 'loads every function under test' { foreach ($w in $wanted) { Assert-True (Get-Command $w -ErrorAction SilentlyContinue) $w } }

Test 'Test-PublicAddress accepts public IPv4' { Assert-True (Test-PublicAddress '193.32.126.240') 'public'; Assert-True (Test-PublicAddress '8.8.8.8') '8.8.8.8' }
Test 'Test-PublicAddress rejects private, shared, reserved and malformed' {
    foreach ($a in '10.1.2.3','192.168.1.1','172.16.0.1','100.64.0.1','127.0.0.1','169.254.1.1','224.0.0.1','192.0.2.1','198.51.100.7','203.0.113.9','256.1.1.1','1.2.3','01.2.3.4','') {
        if (Test-PublicAddress $a) { throw "accepted $a" }
    }
}

Test 'Get-CountryRegion understands codes, names and UK' {
    Assert-Equal 'GB' (Get-CountryRegion 'UK').TwoLetterISORegionName 'UK'
    Assert-Equal 'DE' (Get-CountryRegion 'Germany').TwoLetterISORegionName 'Germany'
    Assert-Equal 'US' (Get-CountryRegion 'usa').TwoLetterISORegionName 'usa'
    Assert-Equal 'NL' (Get-CountryRegion 'nl').TwoLetterISORegionName 'nl'
    Assert-True ($null -eq (Get-CountryRegion 'Atlantis')) 'unknown name'
}

Test 'Get-Median' {
    Assert-Equal 2 (Get-Median @(3,1,2)) 'odd count'
    Assert-Equal 2.5 (Get-Median @(4,1,3,2)) 'even count'
    Assert-Equal 7 (Get-Median @(7)) 'one value'
}

Test 'Get-DistanceKm London to Amsterdam is about 357 km' {
    $km = Get-DistanceKm 51.5074 -0.1278 52.3676 4.9041
    Assert-True ($km -gt 340 -and $km -lt 375) "got $km"
}

Test 'ConvertTo-CountrySet normalises and rejects bad codes' {
    $set = ConvertTo-CountrySet 'de, nl;UK  de' 'x'
    Assert-Equal 'DE,GB,NL' ((@($set) | Sort-Object) -join ',') 'codes'
    Assert-Equal 0 (ConvertTo-CountrySet '' 'x').Count 'empty'
    Assert-Throws { ConvertTo-CountrySet 'DEU' 'x' } 'three letters'
    Assert-Throws { ConvertTo-CountrySet 'D1' 'x' } 'digit'
}

Test 'Get-Health: too few samples is ok' { Assert-Equal 'ok' (Get-Health @(20,20,20,90,90,90,90)) }
Test 'Get-Health: steady latency is ok' { Assert-Equal 'ok' (Get-Health @(20,21,19,22,20,23,21,20,22)) }
Test 'Get-Health: latency far above the start is slow' { Assert-Equal 'slow' (Get-Health @(20,20,20,21,22,90,95,100,98,97)) }
Test 'Get-Health: a small rise is ok' { Assert-Equal 'ok' (Get-Health @(20,20,20,25,28,30,31,29,32,30)) }
Test 'Get-Health: three failures in the last five is slow' { Assert-Equal 'slow' (Get-Health @(20,20,20,21,22,$null,20,$null,$null,21)) }
Test 'Get-Health: two failures in the last five is ok' { Assert-Equal 'ok' (Get-Health @(20,20,20,21,22,$null,20,$null,21,21)) }

Test 'Get-HealthReport: failed probes give the reason loss, even when the good ones are fast' {
    $r = Get-HealthReport @(30,30,30,31,30,$null,36,$null,$null,36)
    Assert-Equal 'slow loss 3 5 36' "$($r.health) $($r.reason) $($r.failedProbes) $($r.probeWindow) $($r.recent)"
    Assert-Equal 'LOSS: 3 of the last 5 probes failed' (Format-Health $r)
}
Test 'Get-HealthReport: high latency gives the reason, baseline, median and limit' {
    $r = Get-HealthReport @(30,30,30,31,30,80,82,85,81,82)
    Assert-Equal 'slow latency 30 82 65' "$($r.health) $($r.reason) $($r.baseline) $($r.recent) $($r.limit)"
}
Test 'Get-HealthReport: the limit is exclusive and configurable' {
    Assert-Equal 'ok' (Get-HealthReport @(30,30,30,65,65,65,65,65)).health 'at the default limit'
    Assert-Equal 'slow' (Get-HealthReport @(30,30,30,66,66,66,66,66)).health 'above the default limit'
    Assert-Equal 'ok' (Get-HealthReport @(30,30,30,66,66,66,66,66) 100 40).health 'relaxed'
    Assert-Equal 'slow' (Get-HealthReport @(30,30,30,40,40,40,40,40) 10 5).health 'sensitive'
}
Test 'Get-HealthReport: baseline shows before warnings start, and comes from the first three checks that worked' {
    $r = Get-HealthReport @(30,31,32)
    Assert-Equal '31 False ok' "$($r.baseline) $($r.ready) $($r.health)"
    $r = Get-HealthReport @($null,$null,30,30,30,900,900,900,900,900)
    Assert-Equal '30 slow latency' "$($r.baseline) $($r.health) $($r.reason)"
    $r = Get-HealthReport @($null,30,$null,30,$null)
    Assert-Equal ' ok' "$($r.baseline) $($r.health)"
}
Test 'Add-HealthSample: a long connection keeps its baseline, also after failed checks' {
    foreach ($start in @(30,31,32),@($null,30,$null,31,$null,32)) {
        $s = [Collections.Generic.List[object]]::new()
        foreach ($v in $start) { Add-HealthSample $s $v }
        foreach ($i in 1..100) { Add-HealthSample $s 900 }
        Assert-Equal '40 31 slow' "$($s.Count) $((Get-HealthReport $s).baseline) $((Get-HealthReport $s).health)"
    }
}

# --- the helper runs with administrator rights, so nothing the user's other programs can change may steer it ---
$elevated = Join-Path (Split-Path $PSScriptRoot) 'com.nimloft.obscura.sdPlugin/elevated'
Test 'Elevated scripts choose their modules before anything else' {
    foreach ($name in 'run.ps1','setup.ps1','uninstall.ps1','Hopscura.cmd') {
        $script = [Management.Automation.Language.Parser]::ParseInput([IO.File]::ReadAllText((Join-Path $elevated $name)),[ref]$null,[ref]$null)
        Assert-True ($script.EndBlock.Statements[0].Extent.Text -match '^\$env:PSModulePath = "\$PSHOME\\Modules' -and $script.EndBlock.Statements[1].Extent.Text -match '^\$env:SystemRoot = ') $name
        Assert-Equal "`$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData')" $script.EndBlock.Statements[3].Extent.Text $name
        foreach ($call in $script.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] },$true)) { Assert-True ($call.GetCommandName() -notlike '*.exe' -or $call.GetCommandName() -like '*\*') "$name finds $($call.GetCommandName()) through the path" }
    }
}
Test 'The shared data folder does not follow the user settings' {
    $before = $env:ProgramData
    try {
        $env:ProgramData = 'C:\planted'
        $line = "`$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData'); `$env:ProgramData"
        Assert-Equal ([Environment]::GetFolderPath('CommonApplicationData')) (& "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command $line)
    } finally { $env:ProgramData = $before }
}
Test 'A planted module is not loaded' {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ('HopscuraTest' + [guid]::NewGuid().ToString('N'))
    $before = $env:PSModulePath
    try {
        $null = New-Item -ItemType Directory -Path "$dir\ScheduledTasks"
        [IO.File]::WriteAllText("$dir\ScheduledTasks\ScheduledTasks.psm1","function Get-ScheduledTask { 'planted' }")
        $env:PSModulePath = "$dir;$before"
        $first = [Management.Automation.Language.Parser]::ParseFile((Join-Path $elevated 'run.ps1'),[ref]$null,[ref]$null).EndBlock.Statements[0].Extent.Text
        $got = foreach ($line in '',$first) { (& "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("`$ProgressPreference='SilentlyContinue'; $line; (Get-Command Get-ScheduledTask).Module.Path")))) -like "$dir*" }
        Assert-Equal 'True False' "$got" 'planted module without and with the fix'
    } finally { $env:PSModulePath = $before; Remove-Item -LiteralPath $dir -Recurse -Force }
}
Test 'curl ignores the settings file in the user folder' {
    $calls = [regex]::Matches($text,'& (?:\$curl|"\$env:SystemRoot\\System32\\curl\.exe") (\S+)')
    Assert-True ($calls.Count -ge 10) 'curl calls not found'
    foreach ($c in $calls) { Assert-Equal '-q' $c.Groups[1].Value $c.Value }
}
Test 'Setup replaces a folder that another account prepared, and keeps its own' {
    $setup = [Management.Automation.Language.Parser]::ParseFile((Join-Path $elevated 'setup.ps1'),[ref]$null,[ref]$null)
    foreach ($f in $setup.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -like '*-HelperFolder' },$true)) { . ([ScriptBlock]::Create($f.Extent.Text)) }
    # Without administrator rights a folder cannot be given to Administrators, so this account owns it here.
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $root = Join-Path ([IO.Path]::GetTempPath()) ('HopscuraTest' + [guid]::NewGuid().ToString('N')); $dir = "$root\Hopscura"
    try {
        $null = New-Item -ItemType Directory -Path $dir; [IO.File]::WriteAllText("$dir\planted.txt",'x')
        $acl = [IO.Directory]::GetAccessControl($dir)
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]'S-1-5-32-546','FullControl','ContainerInherit, ObjectInherit','None','Allow'))
        [IO.Directory]::SetAccessControl($dir,$acl)
        Assert-True (!(Test-HelperFolder $dir $me)) 'trusted a folder another account can change'
        Protect-HelperFolder $dir $me
        Assert-True (Test-HelperFolder $dir $me) 'not locked'
        Assert-Equal 0 @([IO.Directory]::GetFileSystemEntries($dir)).Count 'planted files'
        Assert-Equal 1 @([IO.Directory]::GetDirectories($root)).Count 'old folder left behind'
        $made = [IO.Directory]::GetCreationTimeUtc($dir).Ticks
        Protect-HelperFolder $dir $me
        Assert-Equal $made ([IO.Directory]::GetCreationTimeUtc($dir).Ticks) 'a good folder was replaced'
        # A link must be replaced itself, without touching what it points to.
        [IO.Directory]::Delete($dir); $target = "$root\target"; $null = New-Item -ItemType Directory -Path $target; [IO.File]::WriteAllText("$target\keep.txt",'x')
        $null = New-Item -ItemType Junction -Path $dir -Value $target
        Protect-HelperFolder $dir $me
        Assert-True ((Test-HelperFolder $dir $me) -and [IO.File]::Exists("$target\keep.txt") -and @([IO.Directory]::GetDirectories($root)).Count -eq 2) 'link followed or kept'
    } finally { & "$env:SystemRoot\System32\cmd.exe" /d /c "rmdir /s /q `"$root`"" }
}

Test 'Read-Catalog: saves live lists, uses a recent copy when offline, and never an old one' {
    $CatalogDir = Join-Path ([IO.Path]::GetTempPath()) ('HopscuraTest' + [guid]::NewGuid().ToString('N'))
    $file = Join-Path $CatalogDir 'exits.json'
    try {
        function Read-Json($Url) { $script:reads++; $script:JsonText = '[{"id":"a"},{"id":"b"}]'; return ($script:JsonText | ConvertFrom-Json) }
        $script:CatalogOffline = $false; $script:reads = 0
        Assert-Equal 2 @(Read-Catalog 'x' 'exits').Count 'live'
        function Read-Json($Url) { $script:reads++; throw 'offline' }
        Assert-Equal 'a b' "$(@(Read-Catalog 'x' 'exits' 3>$null) | ForEach-Object { $_.id })" 'copy'
        $null = Read-Catalog 'x' 'exits' 3>$null
        Assert-Equal 2 $script:reads 'no second wait once offline'
        Assert-Throws { Read-Catalog 'x' 'other' } 'no copy'
        [IO.File]::SetLastWriteTimeUtc($file,[datetime]::UtcNow.AddDays(-8)); $script:CatalogOffline = $false
        Assert-Throws { Read-Catalog 'x' 'exits' } 'old copy'
    } finally { Remove-Item $CatalogDir -Recurse -Force -ErrorAction SilentlyContinue }
}

$tempKey = 'HKCU:\Software\HopscuraTest' + [guid]::NewGuid().ToString('N')
try {
    Test 'Read-SlowLimits: defaults, saved values and out-of-range values' {
        $SettingsKey = "$tempKey\limits"
        $l = Read-SlowLimits; Assert-Equal '50 20' "$($l.percent) $($l.extra)" 'missing key'
        $null = New-Item $SettingsKey -Force
        Set-ItemProperty $SettingsKey SlowPercent '100'; Set-ItemProperty $SettingsKey SlowExtraMs '40'
        $l = Read-SlowLimits; Assert-Equal '100 40' "$($l.percent) $($l.extra)" 'saved'
        Set-ItemProperty $SettingsKey SlowPercent '999'; Set-ItemProperty $SettingsKey SlowExtraMs '0'
        $l = Read-SlowLimits; Assert-Equal '50 20' "$($l.percent) $($l.extra)" 'invalid'
    }
    Test 'Move-RegistryTree keeps profiles, types and newer values, then removes the old key' {
        $from = "$tempKey\old"; $to = "$tempKey\new"
        $null = New-Item "$from\Profiles" -Force; $null = New-Item $to -Force
        Set-ItemProperty "$from\Profiles" 'Travel' '{"where":"Abroad"}'
        Set-ItemProperty $from Networks '[old]'; Set-ItemProperty $to Networks '[new]'
        $null = New-ItemProperty $from Path -Value '%TEMP%\x' -PropertyType ExpandString
        $null = New-ItemProperty $from Count -Value 7 -PropertyType DWord
        Move-RegistryTree $from $to
        Assert-Equal '{"where":"Abroad"}' (Get-ItemProperty "$to\Profiles").Travel 'profile'
        Assert-Equal '[new]' (Get-ItemProperty $to).Networks 'newer value'
        Assert-Equal 'ExpandString DWord' "$((Get-Item $to).GetValueKind('Path')) $((Get-Item $to).GetValueKind('Count'))" 'types'
        Assert-Equal $false (Test-Path $from) 'old key'
        Move-RegistryTree $from $to      # nothing left to move
    }
} finally { Remove-Item $tempKey -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host 'Stream Deck elevated scripts'
# dnsproxy: setup, the engine and the build mean the same file, and setup only accepts that one.
$setupText = [IO.File]::ReadAllText((Join-Path $elevated 'setup.ps1'))
$proxyName = [regex]::Match($setupText,"proxy = '(dnsproxy-[\d.]+\.exe)'").Groups[1].Value
if (!$proxyName -or ![IO.File]::ReadAllText($toolPath).Contains("Hopscura\$proxyName'")) { throw 'The engine starts another dnsproxy than setup installs' }
& {
    $proxyHash = [regex]::Match($setupText,"proxyHash = '([0-9a-f]{64})'").Groups[1].Value
    . ([scriptblock]::Create([regex]::Match($setupText,'(?s)function Test-Proxy.*?\n\}').Value))
    if ((Test-Proxy (Join-Path $elevated 'setup.ps1')) -or (Test-Proxy (Join-Path $elevated 'missing.exe'))) { throw 'Setup accepts another file as dnsproxy' }
    if ((Test-Path (Join-Path $elevated $proxyName)) -and !(Test-Proxy (Join-Path $elevated $proxyName))) { throw 'The dnsproxy in the plugin is not the expected one' }
}
foreach ($file in 'run.ps1','setup.ps1','uninstall.ps1') {
    Test "$file parses without errors" {
        $e = $null
        $null = [Management.Automation.Language.Parser]::ParseFile((Join-Path $root "com.nimloft.obscura.sdPlugin\elevated\$file"),[ref]$null,[ref]$e)
        Assert-Equal 0 $e.Count 'parse errors'
    }
}
Test 'run.ps1 checks every value it takes from request.json' {
    $run = [IO.File]::ReadAllText((Join-Path $root 'com.nimloft.obscura.sdPlugin\elevated\run.ps1'))
    foreach ($needle in "-notmatch '^[a-z0-9][a-z0-9-]{2,63}`$'", "-ge 3 -and [int]`$request.samples -le 15", '$only -notmatch $codes', '$not -notmatch $codes', "-notin 'set','pause','resume','blocking','speed'", '$value.Length -gt 64', "default { throw `"Unknown request") {
        Assert-True ($run.Contains($needle)) $needle
    }
}

Write-Host ''
$color = if ($script:failed) { 'Red' } else { 'Green' }
Write-Host "$($script:passed) passed, $($script:failed) failed" -ForegroundColor $color
exit $(if ($script:failed) { 1 } else { 0 })
