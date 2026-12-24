# Hopscura: removes the background helper, run elevated by the app (one Windows prompt).
# Turns the kill switch off, restores Obscura's own DNS, removes the relay firewall rule, then removes the scheduled tasks and
# C:\ProgramData\Hopscura. Saved profiles and history belong to the Windows user, so the app handles those.
# First of all, before any command loads a module: only Windows' own folders, never what the user's settings point to.
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData')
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
# Windows can need a moment to let go of dnsproxy, which ended with the DNS task.
foreach ($try in 1..10) {
    if (!(Test-Path -LiteralPath $dir)) { break }
    try { Remove-Item -LiteralPath $dir -Recurse -Force; break } catch { if ($try -eq 10) { throw }; Start-Sleep -Milliseconds 300 }
}
