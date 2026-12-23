# Hopscura for Stream Deck: one-time setup, run elevated by the plugin (one Windows prompt).
# Copies run.ps1, Hopscura and its DNS service to C:\ProgramData\Hopscura, locks that folder so only Administrators
# and SYSTEM can change it, and registers the scheduled task "Hopscura" that runs run.ps1 with
# Administrator rights for the signed-in user. The plugin runs setup again whenever the bundled files change.
param([Parameter(Mandatory)][string]$Source)
# First of all, before any command loads a module: only Windows' own folders, never what the user's settings point to.
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData')
$ErrorActionPreference = 'Stop'
$TaskName = 'Hopscura'
$dir = Join-Path $env:ProgramData 'Hopscura'

# Only Administrators and SYSTEM own it or can change it, Users read and run, nothing is inherited and nobody else is named.
function Test-HelperFolder([string]$Path,[string]$Owner) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) { return $false }
    try { $acl = [IO.Directory]::GetAccessControl($Path,'Owner, Access') } catch { return $false }
    $sid = [Security.Principal.SecurityIdentifier]
    if (!$acl.AreAccessRulesProtected -or $acl.GetOwner($sid).Value -notin $Owner,'S-1-5-18') { return $false }
    foreach ($rule in $acl.GetAccessRules($true,$true,$sid)) {
        if ($rule.IdentityReference.Value -in 'S-1-5-32-544','S-1-5-18') { continue }
        if ($rule.IdentityReference.Value -ne 'S-1-5-32-545' -or ([int]$rule.FileSystemRights -band -bnot 0x1200a9)) { return $false }
    }
    return $true
}
# Any account can make this folder before Hopscura does, and keep rights to it. Such a folder is moved away, not repaired.
function Protect-HelperFolder([string]$Path,[string]$Owner = 'S-1-5-32-544') {
    $aside = ''
    if ([IO.Directory]::Exists($Path) -or [IO.File]::Exists($Path)) {
        if (Test-HelperFolder $Path $Owner) { return }
        $aside = "$Path.old-$([guid]::NewGuid().ToString('N'))"
        [IO.Directory]::Move($Path,$aside)
    }
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetSecurityDescriptorSddlForm("O:${Owner}D:PAI(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)")
    $null = [IO.Directory]::CreateDirectory($Path,$acl)
    if (!(Test-HelperFolder $Path $Owner)) { throw 'Could not set permissions on the setup folder.' }
    # rmdir removes a link itself, never what it points to.
    if ($aside) { & "$([Environment]::SystemDirectory)\cmd.exe" /d /c "rmdir /s /q `"$aside`"" *> $null }
}
Protect-HelperFolder $dir
foreach ($file in 'run.ps1','Hopscura.cmd','DnsRelay.cs') {
    # A new file each time, so nothing of an older file or link stays.
    $target = Join-Path $dir $file
    if ([IO.File]::Exists($target)) { Remove-Item -LiteralPath $target -Force }
    Copy-Item -LiteralPath (Join-Path $Source $file) -Destination $target
}
& "$env:SystemRoot\System32\icacls.exe" "$dir\*" /reset /C /Q | Out-Null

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
