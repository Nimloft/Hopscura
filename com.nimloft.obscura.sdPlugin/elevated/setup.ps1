# Hopscura for Stream Deck: one-time setup, run elevated by the plugin (one Windows prompt).
# Copies run.ps1, Hopscura and its DNS service to C:\ProgramData\Hopscura, locks that folder so only Administrators
# and SYSTEM can change it, and registers the scheduled task "Hopscura" that runs run.ps1 with
# Administrator rights for the signed-in user. The plugin runs setup again whenever the bundled files change.
param([Parameter(Mandatory)][string]$Source)
# Windows' own folders only. This runs with administrator rights, and the user's module folders and settings can be
# changed by any program. First, because even basic commands load a module.
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$ErrorActionPreference = 'Stop'
$TaskName = 'Hopscura'
$dir = Join-Path $env:ProgramData 'Hopscura'

$icacls = Join-Path $env:SystemRoot 'System32\icacls.exe'

# Another account may have made the folder first and given itself access. /grant:r alone keeps that, so /reset comes first.
function Lock-Folder([string]$Path) {
    & $icacls $Path /reset /Q | Out-Null
    if ($LASTEXITCODE -eq 0) { & $icacls $Path /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null }
    if ($LASTEXITCODE -ne 0) { throw 'Could not set permissions on the setup folder.' }
}

$null = New-Item -ItemType Directory -Force -Path $dir
if ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint) { throw "$dir is a link to another folder. Remove it, then set up again." }
# Owner Administrators; no inherited rights; Administrators and SYSTEM full control, Users read and run only.
& $icacls $dir /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
Lock-Folder $dir
foreach ($file in 'run.ps1','Hopscura.cmd','DnsRelay.cs') {
    # A new file each time, so nothing of an older file or link stays.
    $target = Join-Path $dir $file
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Force }
    Copy-Item -LiteralPath (Join-Path $Source $file) -Destination $target
}
& $icacls "$dir\*" /reset /C /Q | Out-Null

$conhost = Join-Path $env:SystemRoot 'System32\conhost.exe'
$powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
# conhost --headless keeps a window from flashing up while the tool runs.
function New-RunAction([string]$Extra) {
    New-ScheduledTaskAction -Execute $conhost `
        -Argument "--headless `"$powershell`" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$dir\run.ps1`"$Extra"
}

$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit (New-TimeSpan -Minutes 20) -Priority 4
$null = Register-ScheduledTask -TaskName $TaskName -TaskPath '\' -Action (New-RunAction '') -Principal $principal -Settings $settings -Force `
    -Description 'Started by the Hopscura Stream Deck key: finds the fastest exit with Hopscura and connects, or disconnects.'

# Stopping a task leaves the monitor behind its conhost running, still with the old script. End that process too.
function Stop-OldMonitor([string]$Task,[string]$Folder) {
    if (Get-ScheduledTask -TaskName $Task -TaskPath '\' -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $Task -TaskPath '\' }
    foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue)) {
        if ("$($p.CommandLine)".Contains("$Folder\run.ps1") -and "$($p.CommandLine)" -match ' -Monitor\s*$') { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
    }
}

# The monitor runs while Stream Deck runs and stops by itself when the plugin stops, so no time limit.
# An existing monitor keeps its loaded script until stopped. The plugin restarts it on heartbeat.
Stop-OldMonitor "$TaskName Monitor" $dir
$monitorSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 6
$null = Register-ScheduledTask -TaskName "$TaskName Monitor" -TaskPath '\' -Action (New-RunAction ' -Monitor') -Principal $principal `
    -Settings $monitorSettings -Force `
    -Description "Started by the Hopscura Stream Deck plugin: reports Obscura's connection state and latency to the key. Stops when Stream Deck closes."

# Earlier builds used another name for the tasks and folder. Move the saved settings, then remove what is left of it.
$oldTask = 'Obscura Stream Deck'
$oldDir = Join-Path $env:ProgramData 'ObscuraStreamDeck'
Stop-OldMonitor "$oldTask Monitor" $oldDir
& ([ScriptBlock]::Create([IO.File]::ReadAllText((Join-Path $dir 'Hopscura.cmd')))) -Migrate
foreach ($name in "$oldTask Monitor",$oldTask) {
    if (Get-ScheduledTask -TaskName $name -TaskPath '\' -ErrorAction SilentlyContinue) { Unregister-ScheduledTask -TaskName $name -TaskPath '\' -Confirm:$false }
}
if (Test-Path -LiteralPath $oldDir) { Remove-Item -LiteralPath $oldDir -Recurse -Force -ErrorAction SilentlyContinue }
