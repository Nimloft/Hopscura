#!/usr/lib/hopscura/desktop/hopscura-engine
# Hopscura for Linux: the terminal version.
# Joined by tools/linux.ps1 from the files in linux/ and the shared functions in engine/. Change those, then run it.
# Run by hopscura-engine, which is PowerShell 7 inside our own program. Talks to Obscura's service through its socket, the way Obscura's own app does.
param(
    [Alias('h')][switch]$Help,
    [ValidateSet('','Local','International')][string]$Where = '',   # Skip the menu and rank straight away
    [string]$Action,                             # With -Where: 1-5 connects to that rank, T tests all
    [ValidateRange(3,15)][int]$Samples = 5,      # Pings per address when ranking
    [ValidateRange(200,5000)][int]$TimeoutMs = 1000,
    [ValidateRange(1,10)][int]$Top = 5,
    [ValidateRange(0,20)][int]$MaxPerCity = 2,   # 0 = no limit
    [ValidateRange(1,6)][int]$Rounds = 3,        # Test: visits per exit, interleaved
    [ValidateRange(2,10)][int]$PerVisit = 4,     # Test: TCP connections per visit
    [ValidateRange(0,200)][int]$SpeedMB = 25,    # Test: download size per exit, 0 = no speed test
    [string]$CountryCode,
    [switch]$OwnedOnly,
    [string]$Provider = '',                      # Only exits at these hosting companies, as Mullvad names them
    [string]$ExcludeProvider = '',               # Never exits at these hosting companies, e.g. 'DataPacket'
    [ValidateSet('','Abroad','Exclude')][string]$BothHops, [string]$AvoidCountries = '',
    [switch]$SeparateCountries, [switch]$StrictCountries, [switch]$CompareRoutes, [switch]$CompareSpeed,
    [switch]$SpeedTest, [switch]$PrivacyMode, [string]$ProfileName = '',
    [string]$RelayCountries = '', [string]$ExcludeRelays = '', [string]$EntryServer = '', [switch]$ClearRelayFilter,
    [switch]$NewExit, [switch]$SameCity, [switch]$NewEntry,
    [switch]$RankOnly,                           # Rank without connecting
    [string]$ExitCountries = '', [string]$ExcludeCountries = '',
    [string]$ExitId = '',                        # Connect straight to this Obscura exit id
    [switch]$Learned,                            # Use what earlier connections showed when ranking
    [ValidateSet('','inspect','refresh','reset')][string]$FirewallAction = '',
    [ValidateSet('','set','custom','pause','resume','blocking','speed')][string]$DnsAction = '',
    [string]$DnsSpec = '',                       # With -DnsAction: the choice as JSON
    [ValidateSet('','padding','smallMtu','tcp','quantum','autoConnect','rotateKey','reconnect','lan')][string]$ObscuraSetting = '', [switch]$TurnOn,
    [string]$HeartbeatFile = '',                 # The app touches this while it is open. The monitor stops without it.
    [switch]$Status, [switch]$Disconnect, [switch]$Monitor, [switch]$LeakCheck,
    [string]$StatusFile = '', [string]$LogFile = '', [string]$ResultFile = '', [string]$CancelFile = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (!$IsLinux) { throw 'This version is for Linux. On Windows, open Hopscura.bat.' }
if ($Help) {
    @'
Hopscura for Linux

  hopscura                              the menu
  hopscura -Status                      the connection now
  hopscura -Where International         rank exits outside your country (Local: inside it)
  hopscura -Where International -Action 1    and connect to the best one
  hopscura -ExitCountries NL,BE -Where International -Action 1
  hopscura -BothHops Abroad -CompareRoutes   compare three routes and keep the best
  hopscura -ProfileName Travel          connect with a saved profile
  hopscura -NewExit, -SameCity or -NewEntry  move to another server
  hopscura -LeakCheck                   check the exit, DNS and IPv6
  hopscura -SpeedTest                   latency, download and upload of this exit
  hopscura -DnsAction pause             or resume, or speed to compare providers
  hopscura -Disconnect
  hopscura-desktop                      the app

All options: https://github.com/Nimloft/Hopscura/blob/main/docs/linux.md
'@
    return
}
if ([Environment]::UserName -eq 'root') { Write-Host 'Run Hopscura as yourself, without sudo. It asks for your password when it needs it.' -ForegroundColor Red; exit 1 }

$ObscuraApi = 'https://v1.api.prod.obscura.net/api'
$MullvadApi = 'https://api.mullvad.net/app/v1/relays'
$AboutPattern = '\A([0-9]{1,2}|[0-9]{2}:[0-9]{2})\z'
$ServiceLog = '/var/log/obscura/rust-log.ndjson'
$RulesTool = Join-Path $PSScriptRoot 'entry-rules'
$DnsTool = Join-Path $PSScriptRoot 'dns-rules'
$DnsChoiceFile = '/etc/hopscura/dns.conf'
$DnsRun = '/run/hopscura'
$NrptKey = '/sys/class/net/obscuravpn'           # Shared code looks for this to see if Obscura is connected.
$SavedRules = '/etc/hopscura/entry-servers.txt'
$AutoSwitch = $false

# Each folder stands in for a registry key on Windows, with one file per value. Only this user can read them.
$home1 = [Environment]::GetFolderPath('UserProfile')
$base = { param($Name,$Fallback) $v = [Environment]::GetEnvironmentVariable($Name); if ($v -and $v.StartsWith('/')) { $v } else { "$home1/$Fallback" } }
$SettingsKey = "$(& $base 'XDG_CONFIG_HOME' '.config')/hopscura"
$ProfileKey = "$SettingsKey/profiles"
$StateKey = "$(& $base 'XDG_STATE_HOME' '.local/state')/hopscura"
$CatalogDir = "$StateKey/catalog"
$RouteFile = "$StateKey/routes.ndjson"
$env:LOCALAPPDATA = $StateKey                    # Shared code looks here for files only the Windows version makes.
foreach ($dir in $SettingsKey,$ProfileKey,$StateKey,$CatalogDir) {
    $null = [IO.Directory]::CreateDirectory($dir)
    [IO.File]::SetUnixFileMode($dir,[IO.UnixFileMode]'UserRead,UserWrite,UserExecute')
}
$Filter = @{Owned=[bool]$OwnedOnly; Provider=$Provider; MaxPerCity=$MaxPerCity}

