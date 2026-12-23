# Hopscura: removes the background helper, run elevated by the app (one Windows prompt).
# Turns the kill switch off, restores Obscura's own DNS, removes the relay firewall rule, then removes the scheduled tasks and
# C:\ProgramData\Hopscura. Saved profiles and history belong to the Windows user, so the app handles those.
# Windows' own folders only. This runs with administrator rights, and the user's module folders and settings can be
# changed by any program. First, because even basic commands load a module.
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$ErrorActionPreference = 'Stop'
$TaskName = 'Hopscura'
$dir = Join-Path $env:ProgramData 'Hopscura'

foreach ($name in "$TaskName Monitor",$TaskName) {
    if (Get-ScheduledTask -TaskName $name -TaskPath '\' -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $name -TaskPath '\' }
}
# Stopping a task leaves the monitor behind its conhost running.
foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue)) {
    if ("$($p.CommandLine)".Contains("$dir\run.ps1")) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
}

# If DNS or the firewall cannot be restored, stop here and keep the helper, so the user can try again.
& ([ScriptBlock]::Create([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Hopscura.cmd')))) -Cleanup

foreach ($name in "$TaskName Monitor",$TaskName) {
    if (Get-ScheduledTask -TaskName $name -TaskPath '\' -ErrorAction SilentlyContinue) { Unregister-ScheduledTask -TaskName $name -TaskPath '\' -Confirm:$false }
}
if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
