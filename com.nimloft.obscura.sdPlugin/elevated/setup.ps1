# Hopscura for Stream Deck: one-time setup, run elevated by the plugin (one Windows prompt).
# Copies run.ps1, Hopscura and its DNS service to C:\ProgramData\Hopscura, locks that folder so only Administrators
# and SYSTEM can change it, and registers the scheduled task "Hopscura" that runs run.ps1 with
# Administrator rights for the signed-in user. The plugin runs setup again whenever the bundled files change.
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
$TaskName = 'Hopscura'
$dir = Join-Path $env:ProgramData 'Hopscura'

$null = New-Item -ItemType Directory -Force -Path $dir
# Owner Administrators; no inherited rights; Administrators and SYSTEM full control, Users read and run only.
& icacls.exe $dir /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
& icacls.exe $dir /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not set permissions on the setup folder.' }
foreach ($file in 'run.ps1','Hopscura.cmd','DnsRelay.cs') {
    Copy-Item -LiteralPath (Join-Path $Source $file) -Destination (Join-Path $dir $file) -Force
}
& icacls.exe "$dir\*" /reset /C /Q | Out-Null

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
