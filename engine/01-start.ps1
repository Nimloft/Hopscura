<# :
@echo off
rem ===== Hopscura: one self-contained file. Double-click to run, from any folder. =====
rem The batch lines below start PowerShell and hand it the rest of this same file.
setlocal
set "HOPSCURA_CMD=%~f0"
rem Never a powershell.exe that happens to be in the current folder.
set "NoDefaultCurrentDirectoryInExePath=1"
powershell.exe -NoProfile -Command "& ([ScriptBlock]::Create([IO.File]::ReadAllText($env:HOPSCURA_CMD))) %*"
if "%errorlevel%"=="99" exit /b 0
if not defined HOPSCURA_NOPAUSE (echo. & pause)
exit /b
#>
# Hopscura: fastest relay, Top 5 Mullvad exits, exit testing, custom DNS and settings.
# Joined by tools/engine.ps1 from the files in engine/. Change those, then run it.
# Windows PowerShell 5.1 or PowerShell 7. Talks to Obscura's own Windows service the way the Obscura app does
# (named pipe \\.\pipe\obscuravpn), using commands from the open-source obscuravpn-client.
param(
    [string]$Where = '',                         # Local or International: skip the menu and rank straight away
    [ValidateRange(3,15)][int]$Samples = 5,      # Pings per address when ranking
    [ValidateRange(200,5000)][int]$TimeoutMs = 1000,
    [ValidateRange(1,10)][int]$Top = 5,
    [ValidateRange(0,20)][int]$MaxPerCity = 2,   # 0 = no limit
    [ValidateRange(1,6)][int]$Rounds = 3,        # Test: visits per exit, interleaved
    [ValidateRange(2,10)][int]$PerVisit = 4,     # Test: TCP connections per visit
    [ValidateRange(0,200)][int]$SpeedMB = 25,    # Test: download size per exit, 0 = no speed test
    [string]$CountryCode,
    [string]$Action,                             # With -Where: 1-5 connects to that rank, T tests all
    [switch]$OwnedOnly,
    [switch]$RamOnly,                            # Does nothing but say why: all of Mullvad's servers run from RAM
    [switch]$Daita,                              # Does nothing but say why: DAITA needs Mullvad's own app
    [string]$Provider = '',                      # Only exits at these hosting companies, as Mullvad names them, e.g. 'M247,xtom'
    [string]$ExcludeProvider = '',               # Never exits at these hosting companies, e.g. 'DataPacket'
    [ValidateSet('','Abroad','Exclude')][string]$BothHops, [string]$AvoidCountries = '',
    [switch]$SeparateCountries, [switch]$StrictCountries, [switch]$CompareRoutes,
    [switch]$CompareSpeed,                       # With -CompareRoutes: also measure download and upload, and keep the fastest
    [switch]$SpeedTest,                          # Measure latency, download and upload on the current exit
    [ValidateSet('inspect','refresh','reset')][string]$FirewallAction,
    [switch]$PrivacyMode, [string]$ProfileName = '',
    [string]$RelayCountries = '', [string]$ExcludeRelays = '', [switch]$ClearRelayFilter,
    [string]$EntryServer = '',                   # Only this first-hop server, e.g. BRU-001
    [switch]$History,                            # Show local sessions without requesting elevation
    [switch]$Learned,                            # Apply Stream Deck history and temporary exclusions
    [switch]$NewExit,                            # Prefer exits not used in the last 30 minutes
    [switch]$SameCity,                           # Move to another server in the city you are connected to
    [switch]$NewEntry,                           # Keep the exit and move to another entry server
    [switch]$RankOnly,                           # Rank without Administrator rights. No connecting.
    [string]$ExitCountries = '',                 # Only exits in these countries, e.g. 'DE,NL'. Overrides Local/International
    [string]$ExcludeCountries = '',              # Never exits in these countries, e.g. 'US,GB'
    [string]$ExitId = '',                        # Connect straight to this Obscura exit id, e.g. mullvad-nl-ams-wg-005
    [switch]$Disconnect,                         # Disconnect Obscura and exit
    [switch]$Monitor,                            # Watch the connection: state and latency through the tunnel
    [switch]$AutoSwitch,                         # With -Monitor: switch to the fastest exit when the connection gets slow
    [switch]$LeakCheck,                          # Check that traffic and DNS go through the VPN, then exit
    [string]$StatusFile = '',                    # Write progress as JSON to this file (used by the Stream Deck plugin)
    [string]$LogFile = '',                       # Write what a run did to this file: steps, times and error codes, nothing personal
    [string]$ResultFile = '',                    # Write the ranked exits as JSON to this file
    [string]$CancelFile = '',                    # Stop early, restoring the previous connection, when this file appears
    [string]$HeartbeatFile = '',                 # With -Monitor: stop when this file is not touched for 20 s
    [ValidateSet('','set','custom','pause','resume','blocking','speed')][string]$DnsAction = '',
    [string]$DnsSpec = '',                       # With -DnsAction: the choice as JSON
    [ValidateSet('','padding','smallMtu','tcp','quantum','autoConnect','rotateKey','reconnect','lan')][string]$ObscuraSetting = '',
    [switch]$TurnOn,                             # With -ObscuraSetting: on. Without it, off
    [ValidateSet('','on','off','status','test')][string]$KillSwitch = '',   # Block traffic outside the VPN. 'test' changes nothing
    [switch]$BlockLan,                           # With -KillSwitch on: block the local network too
    [switch]$Cleanup,                            # Undo every system change before the helper is removed
    [switch]$Migrate                             # Move settings saved under the old name, then exit (used by setup)
)
# First of all, before any command loads a module: only Windows' own folders, never what the user's settings point to.
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$ObscuraApi = 'https://v1.api.prod.obscura.net/api'
$MullvadApi = 'https://api.mullvad.net/app/v1/relays'
$NrptKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\{fb157da8-6578-4f53-81ea-0a9168e96c1f}'
$DnsTaskName = 'Obscura Custom DNS'
$SettingsKey = 'HKCU:\Software\Hopscura'
$CatalogDir = Join-Path $env:LOCALAPPDATA 'Hopscura\catalog'   # Last server lists, for when the tunnel stops working
$RouteFile = Join-Path $env:LOCALAPPDATA 'Hopscura\routes.ndjson'   # Latency samples. Too many for the registry
$StateKey = 'HKLM:\SOFTWARE\Hopscura'         # Written by the SYSTEM DNS task
$AboutPattern = '\A([0-9]{1,2}|[0-9]{2}:[0-9]{2})\z'   # What the timeline may say about a cause: hours or a time
$LegacyName = 'ObscuraTool'                  # Earlier name. Only used to move existing settings
$ServiceLog = Join-Path $env:windir 'System32\config\systemprofile\AppData\Local\Obscura\logs\rust-log.ndjson'
$Filter = @{Owned=[bool]$OwnedOnly; Provider=$Provider; MaxPerCity=$MaxPerCity}

# ============================================================================================
# Elevation
# ============================================================================================
function Test-Elevated {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)
}
$Admin = Test-Elevated
if (!$History -and !$Admin -and !$RankOnly -and (Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue)) {
    $argLine = (@(foreach ($p in $PSBoundParameters.GetEnumerator()) {
        if ($p.Value -is [Management.Automation.SwitchParameter]) { if ($p.Value) { "-$($p.Key)" } }
        else { "-$($p.Key) `"$($p.Value)`"" }
    }) -join ' ')
    Write-Host 'Asking Windows for Administrator rights (needed to control Obscura)...'
    try {
        if ($env:HOPSCURA_CMD) {
            Start-Process -FilePath ([Environment]::SystemDirectory + "\cmd.exe") -Verb RunAs -ArgumentList "/c `"`"$env:HOPSCURA_CMD`" $argLine`""
        } else {
            Start-Process -FilePath ([Environment]::SystemDirectory + "\WindowsPowerShell\v1.0\powershell.exe") -Verb RunAs -ArgumentList "-NoProfile -NoExit -File `"$PSCommandPath`" $argLine"
        }
        exit 99
    } catch {
        Write-Warning 'Administrator rights were not granted. Continuing with ranking only.'
        $RankOnly = $true
    }
}

