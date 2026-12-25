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

# ============================================================================================
# General helpers
# ============================================================================================
# The app and the plugin read these files at any moment. A finished file is renamed over the old one, so they never see half
# of it. Windows refuses while someone has the old one open in the wrong way, so try again. run.ps1 uses this function too.
function Write-WholeFile([string]$Path,[string]$Text) {
    if ($PSVersionTable.PSVersion.Major -lt 6 -and !('HopscuraFiles' -as [type])) {
        # .NET Framework cannot rename over a file. Add-Type would start the C# compiler for every job.
        $type = [AppDomain]::CurrentDomain.DefineDynamicAssembly([Reflection.AssemblyName]'HopscuraFiles','Run').DefineDynamicModule('HopscuraFiles').DefineType('HopscuraFiles','Public')
        $type.DefinePInvokeMethod('MoveFileExW','kernel32.dll','Public,Static,PinvokeImpl','Standard',[bool],@([string],[string],[int]),'Winapi','Unicode').SetImplementationFlags('PreserveSig')
        $null = $type.CreateType()
    }
    $new = "$Path.$PID.tmp"
    try {
        [IO.File]::WriteAllText($new,$Text)
        for ($try=1; $try -le 15; $try++) {
            if ('HopscuraFiles' -as [type]) { if (('HopscuraFiles' -as [type])::MoveFileExW($new,$Path,1)) { return } }
            else { try { [IO.File]::Move($new,$Path,$true); return } catch {} }
            [Threading.Thread]::Sleep(20)
        }
        [IO.File]::WriteAllText($Path,$Text)
    } finally { [IO.File]::Delete($new) }
}

# Progress for other programs (the Stream Deck plugin). Does nothing without -StatusFile.
function Write-Status([string]$Stage,[hashtable]$Data = @{}) {
    if ($LogFile) { Write-RunLog $Stage $Data }
    if (!$StatusFile) { return }
    if ($env:HOPSCURA_DESKTOP -eq '1') { $Data.origin = 'desktop' }
    $Data.stage = $Stage
    $Data.time = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    try { Write-WholeFile $StatusFile (ConvertTo-Json $Data -Compress) } catch {}
}

# The log of a run (-LogFile). It must be safe to share, so it lists what may go in, not what may not: the name of the step,
# the seconds since the start, and these numbers and yes/no values. Never text, a server, a place, an address or a name.
function Write-RunLog([string]$Stage,[hashtable]$Data = @{}) {
    if ($Stage -notmatch '\A[a-z]{1,14}\z') { return }
    if (!$script:RunClock) { $script:RunClock = [Diagnostics.Stopwatch]::StartNew() }
    $line = [string]::Format([cultureinfo]::InvariantCulture,'{0,6:0.0}  {1}',$script:RunClock.Elapsed.TotalSeconds,$Stage)
    foreach ($name in 'round','rounds','of','visit','count','ms','down','up','ok','on','connected','entry','back','measured','enabled') {
        $value = $Data[$name]
        if ($value -is [bool]) { $line += " $name=$(([string]$value).ToLowerInvariant())" }
        elseif ($value -is [int] -or $value -is [long] -or $value -is [double] -or $value -is [decimal]) { $line += " $name=" + ([IFormattable]$value).ToString('0.##',[cultureinfo]::InvariantCulture) }
    }
    if ([string]$Data.mode -match '\A[A-Za-z]{1,14}\z') { $line += " mode=$($Data.mode)" }
    foreach ($name in 'killError','dnsError') { if ($Data[$name]) { $line += " $name=true" } }
    # Some steps are reported many times while they wait.
    if ($line.Substring(6) -ceq $script:RunLogLast) { return }
    $script:RunLogLast = $line.Substring(6)
    try { [IO.File]::AppendAllText($LogFile,"$line`r`n") } catch {}
}

# Where an error happened: its type, Windows' code for it and the lines of this file it came through, the innermost first.
# Its text can hold a name, an address or a folder. With the version, the lines say which text it was.
function Get-ErrorPlace($Problem) {
    $x = $Problem.Exception
    if (!$x) { return '' }
    while ($x.InnerException -and ($x -is [Management.Automation.RuntimeException] -or $x -is [AggregateException])) { $x = $x.InnerException }
    $code = if ($x -is [ComponentModel.Win32Exception]) { $x.NativeErrorCode } else { $x.HResult }
    $lines = @(([string]$Problem.ScriptStackTrace) -split "`n" | ForEach-Object { if ($_ -match '([0-9]{1,6})\s*\z') { $Matches[1] } } | Select-Object -First 5)
    return ("{0} 0x{1:x8}" -f ($x.GetType().Name -replace '[^A-Za-z]',''),$code) + $(if ($lines.Count) { " at $($lines -join '<')" })
}

# Says whether the VPN is up, so that nobody is told a connection was kept when there was none.
function Write-Cancelled {
    $up = try { (Test-Elevated) -and (Get-ObscuraState).State -eq 'connected' } catch { $false }
    Write-Status 'cancelled' @{connected=$up}
    Write-Host 'Cancelled.'
}

# -CancelFile: the Stream Deck key creates it to stop a run. Checked between steps.
function Test-Cancel {
    if ($CancelFile -and (Test-Path -LiteralPath $CancelFile)) { throw [OperationCanceledException]::new('Cancelled.') }
}

# '-ExitCountries de, NL' -> set of upper-case two-letter codes. Throws on anything else.
function ConvertTo-CountrySet([string]$List,[string]$Name) {
    $set = [Collections.Generic.HashSet[string]]::new()
    foreach ($c in ($List -split '[,; ]+' | Where-Object { $_ })) {
        $code = $c.Trim().ToUpperInvariant()
        if ($code -eq 'UK') { $code = 'GB' }
        if ($code -notmatch '^[A-Z]{2}$') { throw "$Name takes two-letter country codes, e.g. DE,NL. '$c' is not one." }
        $null = $set.Add($code)
    }
    return ,$set
}
$IncludeSet = ConvertTo-CountrySet $ExitCountries '-ExitCountries'
$ExcludeSet = ConvertTo-CountrySet $ExcludeCountries '-ExcludeCountries'

# 'datacamp, m247' -> set of hosting companies as Mullvad names them. Obscura's entry servers and Mullvad's exits do not use
# the same name for one of them.
$HostNames = 'DataPacket','Tzulo','M247','31173','xtom','Eisenia','hostuniversal','HostRoyale','Zenlayer','Blix','techfutures','iRegister','Creanova','Veloxserv','PrivateLayer'
function ConvertTo-HostSet([string]$List) {
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($part in ($List -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
        if ($part -notmatch '\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}\z') { throw "Not a hosting company: '$part'. Use Mullvad's name for it, e.g. DataPacket." }
        $null = $set.Add($(if ($part -in 'Datacamp','Datacamp Limited','CDN77') { 'DataPacket' } else { $part }))
    }
    return ,$set
}
$HostSet = ConvertTo-HostSet $ExcludeProvider

# What limits the exits beyond their country, for a message about finding none.
function Format-ExitLimits {
    $limits = @()
    if ($Filter.Owned) { $limits += 'You allow only servers Mullvad owns.' }
    if ($HostSet.Count) { $limits += "You avoid these hosting companies: $(@($HostSet) -join ', ')." }
    return $limits -join ' '
}

# A misspelt name would exclude nothing, so it is refused. One that has left Mullvad's list is fine: it has no exits.
function Assert-KnownHost($Names,$Servers) {
    $known = @($Servers | ForEach-Object { [string]$_.provider } | Where-Object { $_ }) + $HostNames | Sort-Object -Unique
    foreach ($name in $Names) { if ($name -notin $known) { throw "Mullvad has no hosting company '$name'. Choose from: $($known -join ', ')." } }
}

# Saved profiles are data only. The elevated task never accepts program paths or IPs.
$RuleName = 'Nimloft.Hopscura.RelayBlock'
$RuleProgram = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Obscura VPN\obscura.exe'
$ProfileKey = "$SettingsKey\Profiles"

# The app lists the old names of renamed profiles. Keys, scripts and jobs that are already running may still use one.
function Resolve-ProfileName([string]$Name) {
    if (!$Name) { return '' }
    $exists = { param($Of) [bool](Get-ItemProperty -LiteralPath $ProfileKey -Name $Of -ErrorAction SilentlyContinue).$Of }
    if (& $exists $Name) { return $Name }
    $list = try { @(Read-LocalList 'Renamed') } catch { @() }
    foreach ($item in $list) {
        if ([string]$item.from -eq $Name -and [string]$item.to -match '\A[A-Za-z0-9_-]{1,32}\z' -and (& $exists ([string]$item.to))) { return [string]$item.to }
    }
    return $Name
}

# Earlier builds stored everything under the old product name. Values already saved under the
# new name win, and the old key is removed only after every value has been copied.
function Copy-RegistryTree([string]$From,[string]$To) {
    if (!(Test-Path -LiteralPath $To)) { $null = New-Item -Path $To -Force -ErrorAction Stop }
    $source = Get-Item -LiteralPath $From -ErrorAction Stop
    $have = @((Get-Item -LiteralPath $To).GetValueNames())
    foreach ($name in $source.GetValueNames()) {
        if (!$name -or $name -in $have) { continue }
        $value = $source.GetValue($name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $null = New-ItemProperty -LiteralPath $To -Name $name -Value $value -PropertyType $source.GetValueKind($name) -ErrorAction Stop
    }
    foreach ($child in $source.GetSubKeyNames()) { Copy-RegistryTree "$From\$child" "$To\$child" }
}

function Move-RegistryTree([string]$From,[string]$To) {
    if (!(Test-Path -LiteralPath $From)) { return }
    Copy-RegistryTree $From $To
    Remove-Item -LiteralPath $From -Recurse -Force -ErrorAction Stop
}

function Move-LegacyState {
    try { Move-RegistryTree "HKCU:\Software\$LegacyName" $SettingsKey }
    catch { Write-Warning "Could not move saved settings: $($_.Exception.Message)" }
    if (!$Admin) { return }
    $legacyRule = "Nimloft.$LegacyName.RelayBlock"
    $oldRule = Get-NetFirewallRule -Name $legacyRule -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if ($oldRule) {
        if (Get-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue) {
            Remove-NetFirewallRule -Name $legacyRule -PolicyStore PersistentStore -ErrorAction Stop
        } else {
            Rename-NetFirewallRule -Name $legacyRule -NewName $RuleName -PolicyStore PersistentStore -ErrorAction Stop
            Set-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -NewDisplayName 'Hopscura - blocked relays' -ErrorAction Stop
        }
    }
    $legacyState = "HKLM:\SOFTWARE\$LegacyName"
    if (!(Test-Path -LiteralPath $legacyState)) { return }
    # The NextDNS task has the key's path inside its script, so point it at the new key first.
    $task = Get-ScheduledTask -TaskName $DnsTaskName -TaskPath '\' -ErrorAction SilentlyContinue
    $restart = $false
    if ($task -and $task.Actions[0].Arguments -match '^(.*-EncodedCommand )(\S+)\s*$') {
        $before = $Matches[1]
        $script = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($Matches[2]))
        if ($script.Contains($legacyState)) {
            $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script.Replace($legacyState,$StateKey)))
            $action = New-ScheduledTaskAction -Execute $task.Actions[0].Execute -Argument ($before + $encoded)
            $running = $task.State -eq 'Running'
            $null = Set-ScheduledTask -TaskName $DnsTaskName -TaskPath '\' -Action $action -ErrorAction Stop
            if ($running) { Stop-ScheduledTask -TaskName $DnsTaskName -TaskPath '\'; $restart = $true }
        }
    }
    try { Move-RegistryTree $legacyState $StateKey }
    finally { if ($restart) { Start-ScheduledTask -TaskName $DnsTaskName -TaskPath '\' } }
}

function Read-RoutePolicy {
    $raw = (Get-ItemProperty -LiteralPath $StateKey -Name RelayPolicy -ErrorAction SilentlyContinue).RelayPolicy
    if ($raw) { return ($raw | ConvertFrom-Json) }
    return @{only=''; exclude=''}
}

# For a new connection. Servers skipped by "Find a new entry" only count for the connection it made.
function Read-NextPolicy {
    $saved = Read-RoutePolicy
    if ($saved.skip) { $saved.PSObject.Properties.Remove('skip'); $script:DropSkip = $true }
    return $saved
}

function Test-RelayCountry($Policy,[string]$Code) {
    $Code = $Code.ToUpperInvariant()
    return ($Code -match '^[A-Z]{2}$' -and (!$Policy.only -or $Code -in ($Policy.only -split ',')) -and
        $Code -notin ($Policy.exclude -split ','))
}

# A policy can also name one first-hop server, or some to skip for now. The country rules still apply.
function Test-Relay($Policy,$Relay) {
    if ($Policy.skip -and [string]$Relay.id -in ([string]$Policy.skip -split ',')) { return $false }
    return ((!$Policy.relay -or [string]$Relay.id -eq [string]$Policy.relay) -and (Test-RelayCountry $Policy $Relay.country_code))
}

function New-RelayPolicy([string]$Only,[string]$Exclude,[string]$Entry) {
    if ($Entry -and $Entry -notmatch '\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z') { throw "Not an entry server: '$Entry'. Use its id, e.g. BRU-001." }
    $allowed = ConvertTo-CountrySet $Only 'Relay countries'
    $denied = ConvertTo-CountrySet $Exclude 'Excluded relays'
    foreach ($code in @($allowed) + @($denied)) {
        if (!(Get-CountryRegion $code)) { throw "Unknown entry server country: $code" }
        if ($allowed.Contains($code) -and $denied.Contains($code)) { throw "An entry server country is both allowed and avoided: $code" }
    }
    $made = @{only=($allowed -join ','); exclude=($denied -join ',')}
    if ($Entry) { $made.relay = $Entry }
    return $made
}

# Dot-source in the ranking or picker scope so both stages use identical constraints.
function Use-BothHopPolicy {
    if ($BothHops -notin 'Abroad','Exclude') { throw 'Choose Abroad or Exclude for both hops.' }
    $codes = ConvertTo-CountrySet $AvoidCountries 'Both hops'
    if ($BothHops -eq 'Abroad') {
        if ($OriginCode -notmatch '^[a-z]{2}$') { throw 'No home country available. Check your Windows region.' }
        $null = $codes.Add($OriginCode.ToUpperInvariant())
    }
    if (!$codes.Count) { throw 'Enter countries to exclude from both hops.' }
    $Policy = New-RelayPolicy '' ($codes -join ',') $EntryServer
    $IncludeSet = ConvertTo-CountrySet '' 'Exits'
    $ExcludeSet = $codes
    $ClearRelayFilter = $false
    Write-Host "Both hops exclude $($Policy.exclude). Connecting replaces the entry server rules."
}

# The country used for separation changes with each exit. Keep the user's base
# lists so a later switch does not accumulate stale exclusions.
function Get-BasePolicy($ActivePolicy) {
    if ($ActivePolicy.split) { return New-RelayPolicy $ActivePolicy.baseOnly $ActivePolicy.baseExclude $ActivePolicy.relay }
    return New-RelayPolicy $ActivePolicy.only $ActivePolicy.exclude $ActivePolicy.relay
}

function New-ConnectionPolicy($Base,[string]$Country,[bool]$Split,[bool]$Enforce) {
    if ($Country -notmatch '^[a-z]{2}$') { throw 'Missing exit country.' }
    $Country = $Country.ToUpperInvariant()
    $next = New-RelayPolicy $Base.only $Base.exclude $Base.relay
    if ($Split) {
        $allowed = @($next.only -split ',' | Where-Object { $_ -and $_ -ne $Country })
        if ($next.only -and !$allowed.Count) { throw "No allowed entry server outside $Country." }
        $next = New-RelayPolicy ($allowed -join ',') "$($Base.exclude),$Country" $Base.relay
        $next.baseOnly = [string]$Base.only
        $next.baseExclude = [string]$Base.exclude
    }
    $next.split = $Split
    $next.strict = $Enforce
    $next.exitCountry = $Country
    return $next
}

function Get-CountryViolation($State,$Rules) {
    if (!(Test-Relay $Rules $State.Relay)) { return 'Entry mismatch' }
    if ($Rules.split -and (!$State.Exit.country_code -or $State.Relay.country_code -eq $State.Exit.country_code)) { return 'Same country' }
    if ($Rules.strict -and $Rules.exitCountry -ne $State.Exit.country_code) { return 'Exit country mismatch' }
}

function Get-FirewallReport {
    $effective = Read-RoutePolicy
    $rule = Get-NetFirewallRule -Name $RuleName -PolicyStore ActiveStore -ErrorAction SilentlyContinue
    $addresses = @()
    if ($rule) { $addresses = @(($rule | Get-NetFirewallAddressFilter).RemoteAddress) }
    $blocked = @(foreach ($r in @(Read-Json "$ObscuraApi/relays")) {
        if ($r.ip_v4 -in $addresses -or !(Test-Relay $effective $r)) {
            [pscustomobject]@{id=$r.id; city=$r.city_name; country=$r.country_code; ip=$r.ip_v4; listed=($r.ip_v4 -in $addresses)}
        }
    })
    $enabled = [bool]($rule -and $rule.Enabled -eq 'True' -and $rule.Action -eq 'Block' -and $rule.Direction -eq 'Outbound' -and
        ($rule | Get-NetFirewallApplicationFilter).Program -eq $RuleProgram)
    $info = @{blocked=$blocked; addresses=$addresses; enabled=$enabled; time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()}
    Save-LocalValue 'FirewallReport' ($info | ConvertTo-Json -Depth 5 -Compress)
    Write-Host "Hopscura block enabled: $enabled. $($addresses.Count) addresses."
    $blocked | Format-Table -AutoSize | Out-Host
}

function Save-LocalValue($Name,$Value) {
    if (!(Test-Path $SettingsKey)) { $null = New-Item -Path $SettingsKey -Force }
    Set-ItemProperty -LiteralPath $SettingsKey -Name $Name -Value $Value
}

function Read-LocalList($Name) {
    $value = (Get-ItemProperty -LiteralPath $SettingsKey -Name $Name -ErrorAction SilentlyContinue).$Name
    if ($value) { $value | ConvertFrom-Json | ForEach-Object { $_ } }
}

function New-RouteSample($State,$Measurements) {
    $good = @($Measurements | Where-Object { $null -ne $_ })
    $median = if ($good.Count) { [math]::Round((Get-Median $good),1) }
    $delta = 0.0
    for ($j=1; $j -lt $good.Count; $j++) { $delta += [math]::Abs($good[$j]-$good[$j-1]) }
    $jitter = if ($good.Count -gt 1) { [math]::Round($delta/($good.Count-1),1) }
    [pscustomobject]@{time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); relay=$State.Relay.id
        entry=([string]$State.Relay.country_code).ToUpperInvariant(); exit=$State.Exit.provider_id
        country=([string]$State.Exit.country_code).ToUpperInvariant(); transport=[string]$State.Transport
        ms=$median; jitter=$jitter; attempts=$Measurements.Count; failed=($Measurements.Count-$good.Count)}
}

# The timeline: one JSON line per event, only on this PC. No names of networks, programs or profiles, and no addresses. run.ps1 adds the jobs it runs, the monitor everything else.
function Write-Event([string]$Kind,[hashtable]$Data = @{}) {
    if ((Read-LocalText 'Timeline') -eq '0') { return }
    $path = Join-Path $env:LOCALAPPDATA 'Hopscura\events.ndjson'
    $Data.k = $Kind; $Data.t = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    try {
        $file = Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if ($file -and $file.Length -gt 200000) { [IO.File]::WriteAllLines($path,[string[]]@([IO.File]::ReadAllLines($path) | Select-Object -Last 500)) }
        [IO.File]::AppendAllText($path,(ConvertTo-Json $Data -Compress)+"`n")
    } catch {}
}

# Earlier versions wrote down the names of networks and programs, and the whole text of errors. Setup takes those out.
function Clear-OldLogs {
    $folder = Join-Path $env:LOCALAPPDATA 'Hopscura'
    try { [IO.File]::Delete((Join-Path $folder 'last-run.log')) } catch {}
    $path = Join-Path $folder 'events.ndjson'
    if (![IO.File]::Exists($path)) { return }
    $lines = @(foreach ($line in [IO.File]::ReadAllLines($path)) {
        $e = try { $line | ConvertFrom-Json } catch {}
        if (!$e -or !$e.k) { continue }
        if ([string]$e.about -notmatch $AboutPattern) { $e.PSObject.Properties.Remove('about') }
        if ($e.k -eq 'error') { $e.PSObject.Properties.Remove('text') }
        $e.PSObject.Properties.Remove('note')
        ConvertTo-Json $e -Compress
    })
    Write-WholeFile $path $(if ($lines.Count) { ($lines -join "`n")+"`n" } else { '' })
}

# What changed since the last monitor pass. $Expected: a Hopscura job did it, and run.ps1 has already written that down.
function Get-MonitorEvents([hashtable]$Seen,[string]$State,[string]$Server,[string]$City,[string]$Kill,$Quality,[string]$Blocked,[bool]$Expected) {
    if ($Expected) { $Seen.dropped = $false }
    elseif ($Seen.state) {
        if ($State -eq 'connecting' -and $Seen.state -eq 'connected' -and !$Seen.dropped) { $Seen.dropped = $true; @{k='drop'; server=$Seen.server} }
        elseif ($State -eq 'connected' -and $Seen.dropped) { $Seen.dropped = $false; @{k='back'; server=$Server; city=$City} }
        elseif ($State -eq 'connected' -and $Seen.state -eq 'disconnected') { @{k='on'; server=$Server; city=$City} }
        elseif ($State -eq 'connected' -and $Seen.server -and $Server -ne $Seen.server) { @{k='moved'; server=$Server; city=$City} }
        elseif ($State -eq 'disconnected' -and $Seen.state -eq 'connected') {
            $Seen.dropped = $false
            if ($Blocked) { @{k='strict'; server=$Seen.server; text=$Blocked} } else { @{k='off'; server=$Seen.server} }
        }
        if ($Kill -eq 'blocking' -and $Seen.kill -and $Seen.kill -ne 'blocking') { @{k='blocking'} }
    }
    if ($State -in 'connected','disconnected') { $Seen.state = $State; if ($State -eq 'connected') { $Seen.server = $Server } }
    $Seen.kill = $Kill
    # A connection on the edge of the limit would fill the timeline.
    $time = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    if ($Quality -and $Quality.health -eq 'slow' -and $Seen.health -ne 'slow' -and $time - [long]$Seen.slowAt -gt 600000) {
        $Seen.slowAt = $time
        @{k=$(if ($Quality.reason -eq 'loss') { 'loss' } else { 'slow' }); server=$Server; city=$City; ms=$Quality.recent; failed=$Quality.failedProbes; of=$Quality.probeWindow}
    }
    if ($Quality) { $Seen.health = $Quality.health }
}

function Add-Benchmark($Sample) {
    $all = @($Sample) + @(Read-LocalList 'Benchmarks' | Select-Object -First 99)
    Save-LocalValue 'Benchmarks' (ConvertTo-Json -InputObject $all -Compress -Depth 4)
}

# The last 720 latency samples, newest first. The file has one per line, oldest first, so adding one does not write the rest
# again. The app reads it too (RouteSamples in gui/Data.cs).
function Read-RouteSamples([int]$First = 720) {
    # Without a file they are still where versions before 1.3.0 kept them.
    if (!$RouteFile -or ![IO.File]::Exists($RouteFile)) { Read-LocalList 'RouteSamples' | Select-Object -First $First; return }
    $lines = [IO.File]::ReadAllLines($RouteFile)
    for ($i=$lines.Count-1; $i -ge 0 -and $First -gt 0; $i--) {
        $sample = try { $lines[$i] | ConvertFrom-Json } catch {}
        if ($sample.time) { $sample; $First-- }
    }
}

function Add-RouteSample($Sample) {
    $file = [IO.FileInfo]$RouteFile
    if ($file.Exists -and $file.Length -le 250000) { [IO.File]::AppendAllText($RouteFile,(ConvertTo-Json $Sample -Compress)+"`n"); return }
    # Too long, or the first one in the file: keep the newest, and take over what the registry has.
    $keep = @($Sample) + @(Read-RouteSamples 719)
    [array]::Reverse($keep)
    Write-WholeFile $RouteFile ((@($keep | ForEach-Object { ConvertTo-Json $_ -Compress }) -join "`n") + "`n")
    Remove-ItemProperty -LiteralPath $SettingsKey -Name RouteSamples -ErrorAction SilentlyContinue
}

function Get-NetworkName {
    $adapter = Get-PhysicalAdapter
    if ($adapter) {
        $network = Get-NetConnectionProfile -InterfaceIndex $adapter.Index -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($network) { return [string]$network.Name }
    }
}

function Get-NetworkBinding($Network,$Bindings) {
    if (!$Network) { return }
    foreach ($item in $Bindings) {
        if ($item.network -ceq $Network -and $item.profile -match '^[A-Za-z0-9_-]{1,32}$') { return [string]$item.profile }
    }
}

# Only names that lead to another profile now. One may be in use again, saved in the terminal.
function Get-RenamedProfiles {
    foreach ($item in @(Read-LocalList 'Renamed' | Select-Object -First 50)) {
        $now = Resolve-ProfileName ([string]$item.from)
        if ($now -ne [string]$item.from) { @{from=[string]$item.from; to=$now} }
    }
}

# True when this network already got its profile, also when that has another name since.
function Test-BindingHandled([string]$Handled,[string]$Network,[string]$Binding) {
    if ($Handled -ceq "$Network|$Binding") { return $true }
    return $Handled.StartsWith("$Network|",[StringComparison]::Ordinal) -and (Resolve-ProfileName $Handled.Substring($Network.Length+1)) -eq (Resolve-ProfileName $Binding)
}

function Request-NetworkProfile($Name) { Send-Request @{action='connect'; profile=$Name; why='network'} }

# Queue a job for the elevated task, as the app and the keys do. False when another one is running.
function Send-Request([hashtable]$Job) {
    $dir = Join-Path $env:LOCALAPPDATA 'Hopscura'
    if ((Get-ScheduledTask -TaskName 'Hopscura' -TaskPath '\').State -ne 'Ready') { return $false }
    $path = Join-Path $dir 'request.json'
    $Job.origin = 'network'
    $body = ConvertTo-Json $Job -Compress
    # A request nobody picked up would block every later one.
    if ([IO.File]::Exists($path) -and [math]::Abs(([datetime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($path)).TotalSeconds) -gt 20) { [IO.File]::Delete($path) }
    try { $stream = [IO.File]::Open($path,'CreateNew','Write','None') } catch { return $false }
    try { $bytes=[Text.Encoding]::UTF8.GetBytes($body); $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    Start-ScheduledTask -TaskName 'Hopscura' -TaskPath '\'
    return $true
}

function Show-NetworkProfiles {
    $network = Get-NetworkName
    if (!$network) { throw 'No physical network detected.' }
    $items = @(Read-LocalList 'Networks')
    $items | Format-Table network,profile -AutoSize | Out-Host
    $name = Read-Choice "On joining '$network', connect profile (blank to forget)"
    if ($name) { & { . Select-RouteProfile $name }; $name = Resolve-ProfileName $name }
    $updated = @($items | Where-Object network -CNE $network)
    if ($name) { $updated += @{network=$network;profile=$name} }
    Save-LocalValue 'Networks' (ConvertTo-Json -InputObject $updated -Compress)
}

function Get-RelayBlocks($Policy,$List) {
    $allowed = @{}
    $blocked = @{}
    foreach ($r in $List) {
        $ip = [string]$r.ip_v4
        if (!(Test-PublicAddress $ip) -or $r.country_code -notmatch '^[a-z]{2}$') { throw 'The list of entry servers is not valid. Firewall unchanged.' }
        if (Test-Relay $Policy $r) { $allowed[$ip]=$true }
        else { $blocked[$ip]=$true }
    }
    if (!$allowed.Count -and $Policy.relay) { throw "Entry server $($Policy.relay) is not available, or your country rules do not allow it. Choose another. Firewall unchanged." }
    if (!$allowed.Count) { throw 'No permitted entry server. Firewall unchanged.' }
    foreach ($ip in $blocked.Keys) {
        if ($allowed.ContainsKey($ip)) { throw 'The list of entry servers contradicts itself. Firewall unchanged.' }
        $ip
    }
}

function Set-RelayRule([string[]]$Addresses) {
    $old = Get-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if ($old -and ($old.DisplayName -ne 'Hopscura - blocked relays' -or
        ($old | Get-NetFirewallApplicationFilter).Program -ne $RuleProgram)) { throw 'Unexpected firewall rule owner.' }
    if (!$Addresses.Count) {
        if ($old) { Remove-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction Stop }
        if (Get-NetFirewallRule -Name $RuleName -PolicyStore ActiveStore -ErrorAction SilentlyContinue) { throw 'The entry server block is still active.' }
        return
    }
    if (!(Test-Path -LiteralPath $RuleProgram)) { throw 'Standard Obscura executable not found.' }
    $profiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore -ErrorAction Stop)
    if (!$profiles.Count -or @($profiles | Where-Object { "$($_.Enabled)" -ne 'True' -or "$($_.AllowLocalFirewallRules)" -eq 'False' }).Count) {
        throw 'Windows Firewall must be enabled and permit local rules on all profiles.'
    }
    $argsRule = @{Name=$RuleName; PolicyStore='PersistentStore'; Program=$RuleProgram; Direction='Outbound'
        Action='Block'; Enabled='True'; Profile='Any'; RemoteAddress=$Addresses; ErrorAction='Stop'}
    if ($old) { Set-NetFirewallRule @argsRule }
    else { $null = New-NetFirewallRule @argsRule -DisplayName 'Hopscura - blocked relays' }
    $active = Get-NetFirewallRule -Name $RuleName -PolicyStore ActiveStore -ErrorAction Stop
    $ips = @(($active | Get-NetFirewallAddressFilter).RemoteAddress)
    if ($active.Enabled -ne 'True' -or $active.Action -ne 'Block' -or $active.Direction -ne 'Outbound' -or
        ($active | Get-NetFirewallApplicationFilter).Program -ne $RuleProgram -or
        (Compare-Object $Addresses $ips)) { throw 'Could not confirm that the entry servers are blocked.' }
}

# -List: the servers, when they were read already. Nothing can be read while the VPN is down and the kill switch is on.
# -Known: the addresses to block, when going back to earlier rules. Then the servers are not needed either.
function Set-RelayPolicy($Policy,$List,$Known) {
    $blocks = @()
    if ($null -ne $Known) { $blocks = @($Known) }
    elseif ($Policy.only -or $Policy.exclude -or $Policy.relay -or $Policy.skip) {
        if (!$List) { $List = @(Read-RecentJson "$ObscuraApi/relays") }
        $blocks = @(Get-RelayBlocks $Policy $List)
        Test-Cancel
    }
    if (!(Test-Path $StateKey)) { $null = New-Item -Path $StateKey -Force }
    $priorRule = Get-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    $priorIPs = @()
    if ($priorRule) {
        $priorIPs = @(($priorRule | Get-NetFirewallAddressFilter).RemoteAddress)
        if (!$priorIPs.Count -or 'Any' -in $priorIPs) { throw 'The entry server rule in Windows Firewall was changed by something else.' }
    }
    # What Undo-Connection goes back to: the rules before the first change.
    if (!$script:RulesBefore) { try { $script:RulesBefore = @{policy=(Read-RoutePolicy); blocks=$priorIPs} } catch {} }
    try {
        Set-RelayRule $blocks
        Set-ItemProperty -LiteralPath $StateKey -Name RelayPolicy -Value (ConvertTo-Json $Policy -Compress)
    } catch {
        try { Set-RelayRule $priorIPs } catch { Write-Warning "Firewall rollback failed: $_" }
        throw
    }
    Write-Host "Obscura firewall: $($blocks.Count) blocked entry servers. Stays until changed or cleared."
}

# ============================================================================================
# Kill switch: while it is held, only Obscura, its tunnel and (optionally) the local network can send traffic
# ============================================================================================
# Uses the Windows Filtering Platform directly, so the user's Windows Firewall rules and defaults stay as they are.
# The block is already in place while the VPN is up, so there is no gap when it drops. The filters are not
# persistent: restarting Windows removes them, whatever state Hopscura is in.
function Initialize-KillSwitch {
    if ('HopscuraGate' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
public static class HopscuraGate {
    [StructLayout(LayoutKind.Sequential)] struct Display { public IntPtr Name, About; }
    [StructLayout(LayoutKind.Sequential)] struct Blob { public uint Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Type; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] struct Action { public uint Type; public Guid Callout; }
    [StructLayout(LayoutKind.Sequential)] struct Condition { public Guid Field; public uint Match; public Value Is; }
    [StructLayout(LayoutKind.Sequential)] struct Sublayer {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public ushort Weight; }
    [StructLayout(LayoutKind.Sequential)] struct Filter {
        public Guid Key; public Display Text; public uint Flags; public IntPtr Provider; public Blob Data; public Guid Layer, Sublayer;
        public Value Weight; public uint Count; public IntPtr Conditions; public Action Do; public ulong ContextA, ContextB;
        public IntPtr Reserved; public ulong Id; public Value Effective; }
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmEngineOpen0(string server, uint auth, IntPtr id, IntPtr session, out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionAbort0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer sublayer, IntPtr security);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterGetByKey0(IntPtr engine, ref Guid key, out IntPtr filter);
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr id);
    [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr memory);

    const uint FilterMissing = 0x80320003, SublayerMissing = 0x80320007, Block = 0x1001, Permit = 0x1002;
    const uint U8 = 1, U16 = 2, U32 = 3, BlobType = 12, Net4 = 0x100, Net6 = 0x101, Equal = 0, AllSet = 6;
    public const int MaxFilters = 100;
    static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"), Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    static readonly Guid Accept4 = new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650"), Accept6 = new Guid("a3b42c97-9f04-4672-b87e-cee9c483257f");
    static readonly Guid App = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"), Remote = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7"), RemotePort = new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b"), Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");
    static readonly Guid InterfaceType = new Guid("daf8cd14-e09e-4c93-a5ae-c5c13b73ffca");
    static Guid KeyOf(int n) { return new Guid(0x6d0b6a54, 0x7b1f, 0x4c0e, 0x9d, 0x2a, 0x48, 0x6f, 0x70, 0x73, 0, (byte)n); }

    // One line of the rule list. The highest weight that matches decides.
    public sealed class Rule {
        public string Name; public bool V6, Allow; public int Weight; public Guid Layer;
        public List<object[]> When = new List<object[]>();
        public Rule Is(Guid field, uint match, uint type, object value) { When.Add(new object[] { field, match, type, value }); return this; }
        public override string ToString() { return Weight + (Allow ? " allow " : " block ") + Name + (V6 ? " IPv6" : " IPv4"); }
    }
    // The whole policy as data, so tests can read it without touching Windows.
    public static List<Rule> Rules(bool lan) {
        var all = new List<Rule>();
        foreach (bool v6 in new[] { false, true }) foreach (bool incoming in new[] { false, true }) {
            Guid layer = incoming ? (v6 ? Accept6 : Accept4) : (v6 ? Connect6 : Connect4);
            Func<string, bool, int, Rule> add = (name, allow, weight) => {
                var r = new Rule { Name = name, Allow = allow, Weight = weight, V6 = v6, Layer = layer }; all.Add(r); return r; };
            add("everything else", false, 0);
            add("this PC", true, 15).Is(Flags, AllSet, U32, 1u);
            add("Obscura", true, 15).Is(App, Equal, BlobType, null);
            // Obscura's adapter. Matching its type, not its id, survives Obscura creating the adapter again. A tunnel made by
            // another program matches too, but that program's own traffic to the internet is still blocked.
            add("VPN tunnel", true, 15).Is(InterfaceType, Equal, U32, 53u);
            add("DHCP", true, 14).Is(Protocol, Equal, U8, (byte)17).Is(LocalPort, Equal, U16, (ushort)(v6 ? 546 : 68)).Is(RemotePort, Equal, U16, (ushort)(v6 ? 547 : 67));
            if (v6) { var r = add("neighbour discovery", true, 14).Is(Protocol, Equal, U8, (byte)58); foreach (ushort t in new ushort[] { 133, 134, 135, 136, 137 }) r.Is(LocalPort, Equal, U16, t); }
            if (!lan) continue;
            // Lookups sent to a router would leave the VPN, so they stay blocked when the local network is allowed.
            foreach (ushort port in new ushort[] { 53, 853 }) add("DNS on the local network", false, 12).Is(RemotePort, Equal, U16, port);
            var near = add("local network", true, 10);
            foreach (string net in v6 ? new[] { "fe80::/10", "fc00::/7", "ff00::/8" } : new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/4", "255.255.255.255/32" })
                near.Is(Remote, Equal, v6 ? Net6 : Net4, net);
        }
        return all;
    }

    static void Check(uint code, string what) { if (code != 0) throw new Win32Exception(unchecked((int)code), "Kill switch, " + what + ": 0x" + code.ToString("x8")); }
    static IntPtr Open() { IntPtr e; Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, IntPtr.Zero, out e), "opening the filter engine"); return e; }
    static IntPtr Keep(List<IntPtr> memory, int size) { IntPtr p = Marshal.AllocHGlobal(size); memory.Add(p); return p; }
    static Value Make(uint type, object value, IntPtr app, List<IntPtr> memory) {
        var v = new Value { Type = type };
        if (type == BlobType) v.Data = app;
        else if (type == Net4 || type == Net6) {
            string[] net = ((string)value).Split('/'); byte[] ip = IPAddress.Parse(net[0]).GetAddressBytes(); int bits = int.Parse(net[1]);
            v.Data = Keep(memory, 20);
            if (type == Net6) { Marshal.Copy(ip, 0, v.Data, 16); Marshal.WriteByte(v.Data, 16, (byte)bits); }
            else {
                Array.Reverse(ip); Marshal.Copy(ip, 0, v.Data, 4);
                Marshal.WriteInt32(v.Data, 4, unchecked((int)(bits == 0 ? 0 : uint.MaxValue << (32 - bits))));
            }
        } else v.Data = new IntPtr(Convert.ToInt64(value));
        return v;
    }
    static void Remove(IntPtr engine) {
        for (int n = 1; n <= MaxFilters; n++) { Guid k = KeyOf(n); uint code = FwpmFilterDeleteByKey0(engine, ref k); if (code != FilterMissing) Check(code, "removing a filter"); }
        Guid s = KeyOf(0); uint done = FwpmSubLayerDeleteByKey0(engine, ref s); if (done != SublayerMissing) Check(done, "removing the filter group");
    }
    // All or nothing: Windows applies the whole transaction at once. With "rehearse" it is built, checked and thrown away.
    public static int Set(string program, bool lan, bool rehearse) {
        IntPtr engine = Open(), app = IntPtr.Zero, name = Marshal.StringToHGlobalUni("Hopscura kill switch");
        var memory = new List<IntPtr>(); bool open = false; int count = 0;
        try {
            Check(FwpmGetAppIdFromFileName0(program, out app), "finding Obscura");
            Check(FwpmTransactionBegin0(engine, 0), "starting"); open = true;
            Remove(engine);
            var group = new Sublayer { Key = KeyOf(0), Text = new Display { Name = name }, Weight = 0xffff };
            Check(FwpmSubLayerAdd0(engine, ref group, IntPtr.Zero), "adding the filter group");
            foreach (var rule in Rules(lan)) {
                int size = Marshal.SizeOf(typeof(Condition)); IntPtr list = Keep(memory, Math.Max(1, rule.When.Count) * size);
                for (int i = 0; i < rule.When.Count; i++) {
                    object[] w = rule.When[i];
                    Marshal.StructureToPtr(new Condition { Field = (Guid)w[0], Match = (uint)w[1], Is = Make((uint)w[2], w[3], app, memory) }, IntPtr.Add(list, i * size), false);
                }
                ulong id;
                var f = new Filter { Key = KeyOf(++count), Text = new Display { Name = name }, Layer = rule.Layer, Sublayer = KeyOf(0),
                    Weight = new Value { Type = U8, Data = new IntPtr(rule.Weight) }, Count = (uint)rule.When.Count, Conditions = list,
                    Do = new Action { Type = rule.Allow ? Permit : Block } };
                Check(FwpmFilterAdd0(engine, ref f, IntPtr.Zero, out id), "adding '" + rule + "'");
            }
            if (!rehearse) { Check(FwpmTransactionCommit0(engine), "applying"); open = false; }
            return count;
        } finally {
            if (open) FwpmTransactionAbort0(engine);
            FwpmEngineClose0(engine);
            if (app != IntPtr.Zero) FwpmFreeMemory0(ref app);
            Marshal.FreeHGlobal(name); foreach (IntPtr p in memory) Marshal.FreeHGlobal(p);
        }
    }
    public static void Clear() {
        IntPtr engine = Open(); bool open = false;
        try { Check(FwpmTransactionBegin0(engine, 0), "starting"); open = true; Remove(engine); Check(FwpmTransactionCommit0(engine), "removing"); open = false; }
        finally { if (open) FwpmTransactionAbort0(engine); FwpmEngineClose0(engine); }
    }
    // How many of the filters exist.
    public static int Count() {
        IntPtr engine = Open(); int found = 0;
        try {
            for (int n = 1; n <= MaxFilters; n++) {
                Guid k = KeyOf(n); IntPtr f; uint code = FwpmFilterGetByKey0(engine, ref k, out f);
                if (code == FilterMissing) break;
                Check(code, "reading"); FwpmFreeMemory0(ref f); found++;
            }
            return found;
        } finally { FwpmEngineClose0(engine); }
    }
    public static string Sizes() { return Marshal.SizeOf(typeof(Filter)) + "," + Marshal.SizeOf(typeof(Condition)) + "," + Marshal.SizeOf(typeof(Sublayer)); }
}
'@
}
# Thin wrappers, so tests can stand in for Windows.
function Set-KillSwitchFilters([bool]$Lan,[bool]$Rehearse) { Initialize-KillSwitch; [HopscuraGate]::Set($RuleProgram,$Lan,$Rehearse) }
function Clear-KillSwitchFilters {
    Initialize-KillSwitch; [HopscuraGate]::Clear()
    # Windows remembers the lookups that failed during the block, and would keep saying that those sites do not exist.
    try { Clear-DnsClientCache -ErrorAction Stop } catch {}
}
function Get-KillSwitchFilters { Initialize-KillSwitch; [HopscuraGate]::Count() }

# The saved choice. "lan" keeps printers, file shares and casting working while traffic to the internet is blocked.
function Get-KillSwitch {
    $raw = (Get-ItemProperty -LiteralPath $StateKey -Name KillSwitch -ErrorAction SilentlyContinue).KillSwitch
    $saved = if ($raw) { try { $raw | ConvertFrom-Json } catch {} }
    return @{on=($saved.on -eq $true); lan=($saved.lan -ne $false)}
}

function Save-KillSwitch([bool]$On,[bool]$Lan) {
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name KillSwitch -Value (ConvertTo-Json @{on=$On; lan=$Lan} -Compress)
}

# DNS on the local network leaves the VPN, and the kill switch blocks that.
function Test-LocalServers($Servers) {
    return [bool]@($Servers | Where-Object { [string]$_ -match '^(10\.(?!64\.0\.1$)|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.|169\.254\.|f[cd]|fe80:)' }).Count
}
function Assert-DnsAllowed([string]$Provider,$Servers) {
    if (($Provider -eq 'network' -or (Test-LocalServers $Servers)) -and (Get-KillSwitch).on) {
        throw 'The kill switch blocks DNS servers on your own network. Turn it off first, or choose another DNS server.'
    }
}
function Test-LocalDns {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return $false }
    if ($config.provider -eq 'network') { return $true }
    return (Test-LocalServers $config.servers)
}

# Called once connected. Returns what went wrong, or nothing: a failed kill switch must not undo a working connection.
function Use-KillSwitch {
    $choice = Get-KillSwitch
    if (!$choice.on) { return '' }
    try { $null = Set-KillSwitchFilters $choice.lan $false; return '' }
    catch { Write-Warning $_.Exception.Message; return [string]$_.Exception.Message }
}

# off, ready (starts with the next connection), on, or blocking (the VPN is down and traffic is held)
function Get-KillSwitchState([string]$VpnState) {
    $held = (Get-KillSwitchFilters) -gt 0
    if ($held) { if ($VpnState -eq 'connected') { return 'on' }; return 'blocking' }
    if ((Get-KillSwitch).on) { return 'ready' }
    return 'off'
}

function Invoke-KillSwitch([string]$Mode,[bool]$Lan = $true) {
    switch ($Mode) {
        'off' {
            # The setting first, so the monitor cannot put the filters back.
            for ($try=1; ; $try++) {
                try { Save-KillSwitch $false (Get-KillSwitch).lan; Clear-KillSwitchFilters; break }
                catch { if ($try -ge 2) { throw "The kill switch could not be turned off and may still block the internet. Try again, or restart Windows. $($_.Exception.Message)" } }
            }
            $text = 'Kill switch is off. Traffic is no longer blocked.'
        }
        'on' {
            if (!(Test-Path -LiteralPath $RuleProgram)) { throw 'Obscura was not found in its usual folder, so the kill switch could not let it through.' }
            if (Test-LocalDns) { throw 'Your DNS server is on your own network, which the kill switch blocks. Choose another DNS provider first.' }
            $null = Set-KillSwitchFilters $Lan $true
            $before = Get-KillSwitch
            # It may be on already, and only the choice about the local network changes. That counts while traffic is held too.
            $held = $before.on -and (Get-KillSwitchFilters) -gt 0
            $connected = try { (Get-ObscuraState).State -eq 'connected' } catch { if (!$held) { throw }; $false }
            Save-KillSwitch $true $Lan
            if ($connected -or $held) {
                # Windows changes all filters or none, so after a refusal the earlier ones still work.
                try { $null = Set-KillSwitchFilters $Lan $false }
                catch { Save-KillSwitch $before.on $(if ($before.on) { $before.lan } else { $Lan }); throw }
                $text = if ($connected) { 'Kill switch is on.' } else { 'Kill switch is on, and blocks the internet until the VPN is back.' }
            } else { $text = 'Kill switch is ready. It starts when Obscura connects.' }
        }
        'test' { $text = "Windows accepted all $(Set-KillSwitchFilters $Lan $true) filters. Nothing was changed." }
        'status' {
            $vpn = try { (Get-ObscuraState).State } catch { 'unknown' }
            $text = "Kill switch: $(Get-KillSwitchState $vpn)"
        }
        default { throw 'Unknown kill switch action.' }
    }
    Write-Host $text
    Write-Status 'killswitch' @{text=$text; on=(Get-KillSwitch).on}
}

function Get-RouteVerdict($State,$Policy,[string]$Expected) {
    $violation = Get-CountryViolation $State $Policy
    if ($violation) { return $violation }
    if (!$State.Relay.id -or !$State.Exit.id -or !$State.Relay.country_code -or !$State.Exit.country_code -or !$State.Transport) { return 'Incomplete' }
    if ($Expected -and $State.Exit.id -ne $Expected) { return 'Exit mismatch' }
    if (!$Expected) { return 'No target' }
    return 'Match'
}

function Get-LiveRoute($State) {
    $policy = Read-RoutePolicy
    $expected = (Get-ItemProperty -LiteralPath $StateKey -Name ExpectedExit -ErrorAction SilentlyContinue).ExpectedExit
    Get-RouteVerdict $State $policy $expected
}

function Initialize-RelayFilter {
    if ($script:RelayReady) { return }
    if ($Policy.only -or $Policy.exclude -or $Policy.relay -or $ClearRelayFilter -or $script:DropSkip) { Set-RelayPolicy $Policy }
    $script:DropSkip = $false
    $script:RelayReady = $true
}

# The app's "Maximum privacy", with the same lists (gui/Private.cs, which says why these). Neither server is ever in the home country.
function New-PrivateProfile([string]$HomeCode) {
    $abroad = { param($Codes) @($Codes | Where-Object { $_ -ne $HomeCode }) -join ',' }
    return @{where='Countries'; countries=(& $abroad ('CH','EE','FI','PL')); exclude=''; relay=@{only=(& $abroad ('CH','CZ','PL')); exclude=''}
        privacy=$true; test=$false; strict=$true; separate=$true; hosts='DataPacket'; owned=$true; dns=@{provider='obscura'}}
}

function Save-RouteProfile {
    $name = Read-Choice 'Profile name (letters, digits, underscore or dash)'
    if ($name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid name.' }
    if (((Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue).$name) -and
        (Read-Choice 'Overwrite this profile? [Y/N]') -ne 'Y') { return }
    $mode = Read-Choice 'Exit selection: Local, International, Countries, Abroad (both hops) or Exclude (both hops). Private fills in everything for maximum privacy'
    if ($mode -eq 'Private') {
        $profile = New-PrivateProfile $OriginCode
        if (!(Test-Path $ProfileKey)) { $null = New-Item -Path $ProfileKey -Force }
        Set-ItemProperty -LiteralPath $ProfileKey -Name $name -Value (ConvertTo-Json $profile -Compress)
        Write-Host "Saved $name. Exits in $($profile.countries), entry servers in $($profile.relay.only). Applying it replaces the entry server rules."
        Write-Host 'Strict mode is not a kill switch. Keep that on too, so traffic cannot leave outside the VPN.'
        return
    }
    if ($mode -notin 'Local','International','Countries','Abroad','Exclude') { throw 'Unknown exit selection.' }
    $only = if ($mode -eq 'Countries') { Read-Choice 'Exit countries (DE,NL)' }
    if ($mode -eq 'Countries' -and !(ConvertTo-CountrySet $only 'Exits').Count) { throw 'Enter exit countries.' }
    if ($mode -in 'Abroad','Exclude') {
        $exclude = Read-Choice 'Exclude from both hops (Abroad also excludes your home country)'
        $relay = New-RelayPolicy '' $exclude
        if ($mode -eq 'Exclude' -and !$relay.exclude) { throw 'Enter countries to exclude.' }
    } else {
        $exclude = Read-Choice 'Exclude exits (optional)'
        $null = ConvertTo-CountrySet $exclude 'Excluded exits'
        $relay = New-RelayPolicy (Read-Choice 'Allow only entry servers in these countries (blank for any)') (Read-Choice 'Never enter through these countries (optional)')
    }
    $entry = Read-Choice 'Entry server, e.g. BRU-001 (blank lets Obscura pick the fastest)'
    if ($entry) { $relay.id = [string](New-RelayPolicy '' '' $entry).relay }
    $hostList = ConvertTo-HostSet (Read-Choice 'Never exit at these hosting companies, e.g. DataPacket (optional)')
    $avoidHosts = @($hostList) -join ','
    $ownedOnly = (Read-Choice 'Exit only at servers Mullvad owns, not rented ones? [Y/N]') -eq 'Y'
    $privateRank = (Read-Choice 'Privacy Mode: choose an exit without pinging servers directly? [Y/N]') -eq 'Y'
    $test = (Read-Choice 'Test shortlisted exits through the tunnel before choosing? [Y/N]') -eq 'Y'
    $split = (Read-Choice 'Require different countries on each hop? [Y/N]') -eq 'Y'
    $strict = (Read-Choice 'Strict mode: disconnect if a hop ends up in the wrong country? [Y/N]') -eq 'Y'
    $profile = @{separate=$split;strict=$strict;where=$mode; countries=$only; exclude=$exclude; relay=$relay; privacy=$privateRank; test=$test}
    if ($avoidHosts) { $profile.hosts = $avoidHosts }
    if ($ownedOnly) { $profile.owned = $true }
    if ((Read-Choice "Use the DNS now in use ($((Get-DnsInfo).name)) with this profile? [Y/N, N keeps whatever is set]") -eq 'Y') {
        $dnsNow = Get-DnsInfo
        if ($dnsNow.provider -eq 'network') { throw 'A profile cannot use DNS outside the VPN.' }
        $profile.dns = @{provider=$dnsNow.provider; id=$dnsNow.id; device=($dnsNow.device -replace '--',' ')}
    }
    if (!(Test-Path $ProfileKey)) { $null = New-Item -Path $ProfileKey -Force }
    Set-ItemProperty -LiteralPath $ProfileKey -Name $name -Value (ConvertTo-Json $profile -Compress)
    Write-Host "Saved $name. Applying a profile replaces the entry server rules."
}

function Select-RouteProfile([string]$Name) {
    if ($Name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid profile name.' }
    $Name = Resolve-ProfileName $Name
    $raw = (Get-ItemProperty -LiteralPath $ProfileKey -Name $Name -ErrorAction SilentlyContinue).$Name
    if (!$raw) { throw "Unknown profile: $Name" }
    $p = $raw | ConvertFrom-Json
    $ProfileDns = $null
    if ($p.dns) {
        if ($p.dns.provider -eq 'network') { throw 'A profile cannot use DNS outside the VPN.' }
        $null = Resolve-DnsChoice $p.dns
        $ProfileDns = $p.dns
    }
    if ($p.where -notin 'Local','International','Countries','Abroad','Exclude' -or $p.privacy -isnot [bool] -or $p.test -isnot [bool] -or
        $null -eq $p.relay.only -or $null -eq $p.relay.exclude) { throw 'Invalid profile data.' }
    $allow = ConvertTo-CountrySet $p.countries 'Exits'
    $deny = ConvertTo-CountrySet $p.exclude 'Excluded exits'
    if ($p.where -eq 'Countries' -and !$allow.Count) { throw 'Profile needs exit countries.' }
    $BothHops = if ($p.where -in 'Abroad','Exclude') { $p.where } else { '' }
    $AvoidCountries = $p.exclude
    $EntryServer = [string]$p.relay.id
    $Policy = New-RelayPolicy $p.relay.only $p.relay.exclude $EntryServer
    $ClearRelayFilter = !$Policy.only -and !$Policy.exclude -and !$EntryServer
    $script:RelayReady = $false
    $IncludeSet = $allow
    $ExcludeSet = $deny
    $HostSet = ConvertTo-HostSet $p.hosts
    # In a copy, so it ends with the profile.
    if ($p.owned -eq $true) { $Filter = $Filter.Clone(); $Filter.Owned = $true }
    $SeparateCountries = $p.separate -eq $true
    $StrictCountries = $p.strict -eq $true
    $PrivacyMode = $p.privacy
    $Where = if ($p.where -eq 'Local') { 'Local' } else { 'International' }
    $Action = if ($p.test) { 'T' } else { '1' }
    $ProfileName = $Name
}

# Starts reading lists that are needed soon, all at the same time. Read-Json takes them from here.
function Start-ListDownload([string[]]$Urls) {
    $script:Downloads = @{}; $script:DownloadClock = [Diagnostics.Stopwatch]::StartNew()
    try {
        $null = [Reflection.Assembly]::Load('System.Net.Http, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a')
        $handler = [Net.Http.HttpClientHandler]::new()
        $handler.AutomaticDecompression = [Net.DecompressionMethods]'GZip,Deflate'
        $client = [Net.Http.HttpClient]::new($handler)
        $client.Timeout = [TimeSpan]::FromSeconds(35)
        foreach ($url in $Urls) { $script:Downloads[$url] = $client.GetByteArrayAsync($url) }
    } catch {}     # Read-Json then asks for them itself.
}

# A list this run read from the internet less than two minutes ago, or a new one. Never a saved copy.
function Read-RecentJson([string]$Url) {
    $had = if ($script:LiveLists) { $script:LiveLists[$Url] }
    if ($had -and $had.clock.Elapsed.TotalSeconds -lt 120) { return ($had.text | ConvertFrom-Json) }
    return Read-Json $Url
}

function Read-Json($Url) {
    $last = if ($HaveCatalogCopy) { 1 } else { 3 }
    $wait = if ($HaveCatalogCopy) { 12 } else { 35 }
    for ($attempt=1; $attempt -le $last; $attempt++) {
        try {
            $early = if ($script:Downloads) { $script:Downloads[[string]$Url] }
            if ($early) { $script:Downloads.Remove([string]$Url) }
            # One that nobody used for two minutes, such as while the menu waited for an answer, no longer counts as live.
            if ($early -and !($script:DownloadClock.Elapsed.TotalSeconds -ge 120)) {
                try { if (!$early.Wait($wait*1000)) { throw 'The operation has timed out.' } } catch { throw $_.Exception.GetBaseException() }
                $bytes = $early.Result
            } else { $bytes = (Invoke-WebRequest -UseBasicParsing -Uri $Url -TimeoutSec $wait).RawContentStream.ToArray() }
            $script:JsonText = [Text.Encoding]::UTF8.GetString($bytes)
            $list = $script:JsonText | ConvertFrom-Json
            if (([string]$Url).StartsWith("$ObscuraApi/")) {
                if (!$script:LiveLists) { $script:LiveLists = @{} }
                $script:LiveLists[[string]$Url] = @{text=$script:JsonText; clock=[Diagnostics.Stopwatch]::StartNew()}
            }
            return $list
        } catch {
            if ($attempt -eq $last) {
                $why = if ($Admin -and (Get-KillSwitch).on -and (Get-KillSwitchFilters) -gt 0) { ' The kill switch may be blocking it. Turn it off to connect this way.' }
                throw "Cannot read $Url - $($_.Exception.Message)$why"
            }
            Start-Sleep -Seconds $attempt
        }
    }
}

# Server lists used to find or name an exit. When the tunnel stops carrying traffic the lists cannot be read either,
# so a copy up to 7 days old makes it possible to leave that exit. The firewall and strict mode always read live lists.
function Read-Catalog([string]$Url,[string]$Name) {
    $file = if ($CatalogDir) { [IO.Path]::Combine($CatalogDir,"$Name.json") }
    $HaveCatalogCopy = $file -and [IO.File]::Exists($file) -and ([datetime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($file)).TotalDays -lt 7
    if (!($HaveCatalogCopy -and $script:CatalogOffline)) {
        $script:JsonText = $null
        try {
            $live = Read-Json $Url
            if ($file -and $script:JsonText) {
                try { $null = [IO.Directory]::CreateDirectory($CatalogDir); Write-WholeFile $file $script:JsonText } catch {}
            }
            return $live
        } catch { if (!$HaveCatalogCopy) { throw }; $script:CatalogOffline = $true }
        Write-Warning 'The server lists cannot be read now. Using the last saved copy.'
    }
    return ([IO.File]::ReadAllText($file) | ConvertFrom-Json)
}

# Who hosts an entry server. Obscura does not say, so this goes by the network that announces its address. Every one of these
# belonged to Datacamp Limited, which Mullvad calls DataPacket, when they were looked up in RIPEstat on 23 December 2026.
# Any other address is unknown, never "different".
$EntryHosts = [ordered]@{DataPacket=@('121.127.40.0/24','121.127.44.0/24','138.199.24.0/23','138.199.40.0/23','138.199.51.0/24','152.233.22.0/23'
    '152.233.58.0/24','152.233.78.0/24','156.146.53.0/24','169.150.246.0/24','185.156.47.0/24','185.229.190.0/23','195.181.166.0/24','195.181.170.0/24'
    '212.102.40.0/23','212.102.48.0/24','212.102.54.0/23','212.102.58.0/23','46.151.196.0/24','79.127.130.0/24','79.127.137.0/24','79.127.207.0/24'
    '79.127.209.0/24','79.127.216.0/24','79.127.221.0/24','79.127.223.0/24','79.127.224.0/24','79.127.229.0/24','79.127.246.0/24','79.127.249.0/24'
    '79.127.255.0/24','84.17.54.0/23','87.249.128.0/24','89.187.166.0/23','89.187.170.0/23','89.187.184.0/22','89.222.109.0/24','89.222.113.0/24'
    '95.173.193.0/24','95.173.207.0/24'); 'IT7 Networks'=@('212.50.232.0/22')}
function Get-EntryHost([string]$Address) {
    if (!(Test-PublicAddress $Address)) { return '' }
    $number = { param($Text) $b = [Net.IPAddress]::Parse($Text).GetAddressBytes(); [Array]::Reverse($b); [BitConverter]::ToUInt32($b,0) }
    $ip = & $number $Address
    foreach ($name in $EntryHosts.Keys) {
        foreach ($range in $EntryHosts[$name]) {
            $start,$bits = $range.Split('/')
            $from = & $number $start
            if ($ip -ge $from -and $ip -lt $from + [math]::Pow(2,32-[int]$bits)) { return $name }
        }
    }
    return ''
}

# The companies behind both hops, and whether Mullvad owns the exit and runs it from RAM only. From the lists saved last.
# Nothing is looked up. Empty is unknown.
function Get-HopHosts([string]$Relay,[string]$Server) {
    $hosts = @{entry=''; exit=''; owned=$null; ram=$null}
    if (!$CatalogDir -or $Relay -notmatch '\A[A-Za-z0-9-]{2,32}\z' -or $Server -notmatch '\A[a-z0-9-]{3,64}\z') { return $hosts }
    try {
        $row = [IO.File]::ReadAllText([IO.Path]::Combine($CatalogDir,'relays.json')) | ConvertFrom-Json | ForEach-Object { $_ } | Where-Object { $_.id -eq $Relay } | Select-Object -First 1
        $hosts.entry = Get-EntryHost ([string]$row.ip_v4)
    } catch {}
    # The list is long, so only this server's line is read.
    try {
        $all = [IO.File]::ReadAllText([IO.Path]::Combine($CatalogDir,'mullvad.json'))
        $line = [regex]::Match($all,"`"hostname`":`"$Server`"[^{}]*").Value
        $hosts.exit = [regex]::Match($line,'"provider":"([^"\\]{1,40})"').Groups[1].Value
        foreach ($pair in @('owned','owned'),@('ram','stboot')) {
            $found = [regex]::Match($line,"`"$($pair[1])`":(true|false)")
            if ($found.Success) { $hosts[$pair[0]] = $found.Groups[1].Value -eq 'true' }
        }
    } catch {}
    return $hosts
}

# Only send ICMP to literal public IPv4 addresses. Ignore private and special ranges.
function Test-PublicAddress([string]$Address) {
    $ip = $null
    if ($Address -notmatch '^([0-9]{1,3}\.){3}[0-9]{1,3}$' -or
        ![Net.IPAddress]::TryParse($Address,[ref]$ip) -or $ip.ToString() -ne $Address) { return $false }
    $a,$b,$c,$d = $ip.GetAddressBytes()
    return !($a -in 0,10,127 -or $a -ge 224 -or
        ($a -eq 100 -and $b -ge 64 -and $b -le 127) -or
        ($a -eq 169 -and $b -eq 254) -or ($a -eq 172 -and $b -ge 16 -and $b -le 31) -or
        ($a -eq 192 -and ($b -eq 168 -or ($b -eq 0 -and $c -in 0,2) -or ($b -eq 88 -and $c -eq 99))) -or
        ($a -eq 198 -and ($b -in 18,19 -or ($b -eq 51 -and $c -eq 100))) -or
        ($a -eq 203 -and $b -eq 0 -and $c -eq 113))
}

function Get-CountryRegion([string]$Name) {
    $Name = $Name.Trim()
    if ($Name -in 'UK','U.K.','Britain','Great Britain','England','Scotland','Wales','Northern Ireland') { $Name='GB' }
    if ($Name -in 'USA','United States of America') { $Name='US' }
    if ($Name -match '^[a-z]{2}$') {
        try { return [Globalization.RegionInfo]::new($Name.ToUpperInvariant()) } catch { return }
    }
    foreach ($culture in [Globalization.CultureInfo]::GetCultures('SpecificCultures')) {
        try { $region=[Globalization.RegionInfo]::new($culture.Name) } catch { continue }
        if ($region.TwoLetterISORegionName -match '^[A-Z]{2}$' -and
            $Name -in $region.EnglishName,$region.NativeName,$region.DisplayName,$region.ThreeLetterISORegionName) {
            return $region
        }
    }
}

# Country of your own internet connection, from Cloudflare's trace page. The request is bound to the physical
# adapter, so it reports your real location even while a VPN is connected. Returns nothing if that isn't possible:
# without a physical adapter the answer would be the VPN exit's country, which is wrong.
function Get-IpCountry {
    $physical = Get-PhysicalAdapter
    if (!$physical) { return }
    $trace = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $physical.IP --connect-timeout 4 --max-time 6 'https://1.1.1.1/cdn-cgi/trace'
    if ($LASTEXITCODE -ne 0) { return }
    $loc = (($trace | Where-Object { $_ -like 'loc=*' } | Select-Object -First 1) -replace '^loc=','').Trim()
    if ($loc -match '^[A-Z]{2}$' -and $loc -notin 'XX','T1') { return Get-CountryRegion $loc }
}

# Fallback: the country set in Windows (Settings > Time & language > Region), then the regional format.
function Get-WindowsCountry {
    $geo = Get-ItemPropertyValue -LiteralPath 'HKCU:\Control Panel\International\Geo' -Name Name -ErrorAction SilentlyContinue
    if ($geo -match '^[A-Z]{2}$') { $r = Get-CountryRegion $geo; if ($r) { return $r } }
    $culture = [Globalization.RegionInfo]::CurrentRegion.TwoLetterISORegionName
    if ($culture -match '^[A-Z]{2}$') { return Get-CountryRegion $culture }
}

function Get-Median($Values) {
    $sorted = @($Values | Sort-Object)
    $n = $sorted.Count
    return ($sorted[[int][math]::Floor(($n-1)/2)] + $sorted[[int][math]::Floor($n/2)]) / 2.0
}

function Get-DistanceKm($Lat1,$Lon1,$Lat2,$Lon2) {
    $rad = [math]::PI / 180
    $dLat = ($Lat2-$Lat1)*$rad
    $dLon = ($Lon2-$Lon1)*$rad
    $h = [math]::Pow([math]::Sin($dLat/2),2) + [math]::Cos($Lat1*$rad)*[math]::Cos($Lat2*$rad)*[math]::Pow([math]::Sin($dLon/2),2)
    # 1.0, not 1: an integer first argument makes PowerShell pick Math.Min(int,int) and truncate.
    return 2 * 6371 * [math]::Asin([math]::Min(1.0,[math]::Sqrt($h)))
}

function Get-CountryName($Code) {
    try { return [Globalization.RegionInfo]::new(([string]$Code).ToUpperInvariant()).EnglishName } catch { return ([string]$Code).ToUpperInvariant() }
}

function Read-Choice([string]$Prompt) { return ([string](Read-Host $Prompt)).Trim() }

# ICMP from a chosen source address. Windows sends a packet out of the adapter that owns its source
# address, so binding to the physical adapter measures your own line even while Obscura is connected.
# Made only when something is pinged: compiling it takes a moment.
function Initialize-Ping {
    if ('ObscuraIcmp' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
public static class ObscuraIcmp {
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern IntPtr IcmpCreateFile();
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern bool IcmpCloseHandle(IntPtr handle);
    [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint IcmpSendEcho2Ex(IntPtr handle, IntPtr evt,
        IntPtr apc, IntPtr ctx, uint source, uint destination, byte[] data, ushort size, IntPtr options,
        IntPtr reply, uint replySize, uint timeout);
    static uint ToAddress(string ip) { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }
    public static int[] Ping(string source, string[] targets, int timeoutMs, int parallel) {
        int[] result = new int[targets.Length];
        uint from = string.IsNullOrEmpty(source) ? 0u : ToAddress(source);
        ParallelOptions options = new ParallelOptions();
        options.MaxDegreeOfParallelism = parallel;
        // Each ping keeps a thread waiting, and Windows adds threads only slowly by itself.
        int threads, io;
        System.Threading.ThreadPool.GetMinThreads(out threads, out io);
        if (threads < parallel) { System.Threading.ThreadPool.SetMinThreads(parallel, io); }
        Parallel.For(0, targets.Length, options, () => IcmpCreateFile(), (i, state, handle) => {
            result[i] = -1;
            IntPtr reply = Marshal.AllocHGlobal(512);
            try {
                byte[] data = new byte[32];
                uint count = IcmpSendEcho2Ex(handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, from,
                    ToAddress(targets[i]), data, (ushort)data.Length, IntPtr.Zero, reply, 512, (uint)timeoutMs);
                if (count > 0 && Marshal.ReadInt32(reply, 4) == 0) { result[i] = Marshal.ReadInt32(reply, 8); }
            } finally { Marshal.FreeHGlobal(reply); }
            return handle;
        }, handle => IcmpCloseHandle(handle));
        return result;
    }
}
'@
}

# The adapter that carries the default route outside any VPN tunnel.
function Get-PhysicalAdapter {
    $vpn = 'Obscura|WireGuard|Wintun|Mullvad|Nym|TAP-|TUN|Tunnel'
    $best = $null
    foreach ($route in @(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue)) {
        $adapter = Get-NetAdapter -InterfaceIndex $route.ifIndex -ErrorAction SilentlyContinue
        if (!$adapter -or $adapter.Status -ne 'Up' -or "$($adapter.Name) $($adapter.InterfaceDescription)" -match $vpn) { continue }
        $metric = $route.RouteMetric + (Get-NetIPInterface -InterfaceIndex $route.ifIndex -AddressFamily IPv4).InterfaceMetric
        $ip = Get-NetIPAddress -InterfaceIndex $route.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
            Where-Object { $_.IPAddress -notlike '169.254.*' } | Select-Object -First 1
        if ($ip -and (!$best -or $metric -lt $best.Metric)) {
            $best = [pscustomobject]@{IP=$ip.IPAddress; Name=$adapter.Name; Index=$route.ifIndex; Metric=$metric; Hop=[string]$route.NextHop}
        }
    }
    return $best
}

# ============================================================================================
# Obscura service (pipe). Needs Administrator. The status reply holds the account number: never print it raw.
# ============================================================================================
# -TimeoutMs gives up on a slow reply, for calls the monitor makes. 0 waits.
function Read-PipeBytes($Pipe,[int]$Count,[int]$TimeoutMs = 0) {
    $buffer = New-Object byte[] $Count
    $done = 0
    while ($done -lt $Count) {
        if ($TimeoutMs) {
            $wait = $Pipe.ReadAsync($buffer,$done,$Count-$done)
            if (!$wait.Wait($TimeoutMs)) { throw 'The Obscura service took too long to answer.' }
            $read = $wait.Result
        } else { $read = $Pipe.Read($buffer,$done,$Count-$done) }
        if ($read -le 0) { throw 'The Obscura service closed the connection.' }
        $done += $read
    }
    return ,$buffer
}

function Invoke-ObscuraService($Command,[int]$TimeoutMs = 0) {
    $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Command -Compress -Depth 12))
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.','obscuravpn',[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
    try {
        try { $pipe.Connect(5000) } catch {
            $inner = $_.Exception
            while ($inner.InnerException) { $inner = $inner.InnerException }
            if ($inner -is [UnauthorizedAccessException]) { throw 'The Obscura service refused access. Run as Administrator.' }
            if (!(Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue)) { throw 'Obscura VPN is not installed.' }
            throw 'The Obscura VPN service is not responding. Check that Obscura is installed and running.'
        }
        $length = [BitConverter]::GetBytes([uint32]$body.Length)
        [Array]::Reverse($length)
        $pipe.Write($length,0,4)
        $pipe.Write($body,0,$body.Length)
        $pipe.Flush()
        $head = Read-PipeBytes $pipe 4 $TimeoutMs
        [Array]::Reverse($head)
        $size = [BitConverter]::ToUInt32($head,0)
        if ($size -gt 10000000) { throw 'The Obscura service reply was too large.' }
        $reply = [Text.Encoding]::UTF8.GetString((Read-PipeBytes $pipe $size $TimeoutMs)) | ConvertFrom-Json
    } finally { $pipe.Dispose() }
    $names = @($reply.PSObject.Properties.Name)
    if ($names -contains 'Err') { throw "The Obscura service returned an error: $($reply.Err)" }
    if ($names -notcontains 'Ok') { throw 'Unexpected reply from the Obscura service. The app may have been updated.' }
    return $reply.Ok
}

function Get-ObscuraStatus { Invoke-ObscuraService @{getStatus=@{knownVersion=$null}} }

# Obscura's service can hang while Windows starts, and ends up stopped. Only a request to connect starts it again, so one
# that somebody stopped on purpose stays off until then. A start that Windows is still working on gets its time.
function Start-ObscuraService([int]$Seconds = 75) {
    $name = 'Obscura VPN Service'
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if (!$service) { return }     # What follows says that Obscura is missing.
    if ($service.Status -eq 'Running') { try { $null = Get-ObscuraStatus; return } catch {} }
    if ($service.StartType -eq 'Disabled') { throw "Obscura's service is disabled in Windows. In the Services app, set '$name' to Automatic, then connect again." }
    Write-Status 'service'
    Write-Host "Starting Obscura's service..."
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $tries = 0; $why = ''
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        Test-Cancel
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($service.Status -eq 'Running') { try { $null = Get-ObscuraStatus; return } catch {} }
        elseif ($service.Status -eq 'Stopped') {
            if ($tries -ge 2) { break }
            $tries++
            try { $service.Start() } catch { $why = " Windows said: $($_.Exception.GetBaseException().Message)" }
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Obscura's service did not start.$why Open the Obscura app, or restart this PC."
}

function Get-ObscuraState($Status) {
    if (!$Status) { $Status = Get-ObscuraStatus }
    $vpn = $Status.vpnStatus
    $state = @($vpn.PSObject.Properties.Name)[0]
    if ($state -notin 'connected','connecting','disconnected') { throw 'Unexpected status from the Obscura service. The app may have been updated.' }
    $detail = $vpn.$state
    [pscustomobject]@{State=$state; Relay=$detail.relay; Exit=$detail.exit; Transport=$detail.transport
        ConnectError=$detail.connectError; TunnelArgs=$detail.tunnelArgs; LastExit=$Status.lastExit; Version=[string]$Status.version}
}

function Format-ObscuraState($S) {
    switch ($S.State) {
        'connected'  { "connected via relay $($S.Relay.id) ($($S.Relay.city_name)) to exit $($S.Exit.provider_id) ($($S.Exit.city_name)), $($S.Transport)" }
        'connecting' { 'connecting' + $(if ($S.ConnectError) { " (last error: $($S.ConnectError))" } else { '' }) }
        default      { 'disconnected' }
    }
}

function Assert-StrictExit([string]$Id,[string]$Country) {
    if ($Id -notmatch '^[a-z0-9][a-z0-9-]{2,63}$' -or $Country -notmatch '^[a-z]{2}$') {
        throw 'Strict mode requires a specific exit and country.'
    }
    $matchesById = @((Read-RecentJson "$ObscuraApi/exits2").exits | Where-Object { $_.id -ceq $Id })
    if ($matchesById.Count -ne 1 -or $matchesById[0].country_code -ne $Country) {
        throw "Strict mode blocked exit outside $Country or unavailable in the catalog."
    }
}

function Set-ObscuraTunnel($Selector,[bool]$Active,[switch]$RankedExit) {
    # Reconnect, resume and restore can carry an old or automatic selector.
    if ($Active -and !$RankedExit) {
        $currentRules = Read-RoutePolicy
        if ($currentRules.strict) {
            Assert-StrictExit $Selector.exit.id $currentRules.exitCountry
            $Selector = @{exit=@{id=[string]$Selector.exit.id}}
            $Policy = $currentRules
            Set-RelayPolicy $Policy
            $script:RelayReady = $true
        }
    }
    if ($Active) { Initialize-RelayFilter; Update-WireGuardKey }
    $tunnel = if ($Selector) { @{exit=$Selector} } else { $null }
    $null = Invoke-ObscuraService @{setTunnelArgs=@{args=$tunnel; active=$Active}}
    if (!(Test-Path $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name ExpectedExit -Value $(if ($Active) { [string]$Selector.exit.id } else { '' })
}

# Waits until Obscura's status is another one than this version, or the time is up. Obscura says so at once.
function Wait-ObscuraChange([string]$Version,[int]$Ms) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $watch = if ($Version) { try { Open-StatusWatch $Version } catch {} }
    if (!$watch) { Start-Sleep -Milliseconds ([math]::Min(250,$Ms)); return }
    try { $null = $watch.read.Wait($Ms) } catch {} finally { $watch.pipe.Dispose() }
    # It can have a lot to say while it connects.
    $left = 50 - $clock.ElapsedMilliseconds
    if ($left -gt 0) { Start-Sleep -Milliseconds $left }
}

function Wait-ObscuraConnected([string]$ExitId,[int]$Seconds=45) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lastError = $null
    $now = Get-ObscuraState
    # Right after asking, this can still be the connection from before. Give Obscura time to start on the new one.
    if ($now.State -eq 'connected') { Start-Sleep -Milliseconds 500; $now = $null }
    do {
        if ($now) { Wait-ObscuraChange $now.Version 500 }
        $now = Get-ObscuraState
        if ($now.State -eq 'connected' -and (!$ExitId -or $now.Exit.id -eq $ExitId)) {
            if (($Policy.split -or $Policy.strict) -and (Get-CountryViolation $now $Policy)) {
                Set-ObscuraTunnel $null $false
                throw 'Country policy mismatch. Disconnect requested.'
            }
            # Separation adds the exit country to the relay block only. Validate
            # the exit against the original shared restrictions, without that addition.
            if ($BothHops -and $ExitId -and !(Test-RelayCountry (Get-BasePolicy $Policy) $now.Exit.country_code)) {
                Set-ObscuraTunnel $null $false
                throw 'Unapproved or unknown exit country. Disconnect requested.'
            }
            if (($Policy.only -or $Policy.exclude -or $Policy.relay -or $Policy.skip) -and !(Test-Relay $Policy $now.Relay)) {
                Set-ObscuraTunnel $null $false
                throw 'Obscura chose an unapproved or unknown entry server. Disconnect requested.'
            }
            return $now
        }
        if ($now.ConnectError) { $lastError = $now.ConnectError }
        Test-Cancel
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    $target = if ($ExitId) { " to $ExitId" } else { '' }
    $hint = try { if (!(Get-ObscuraStatus).featureFlags.tcpTlsTunnel) { ' If this network restricts VPNs, turn on the TCP/TLS tunnel in Settings.' } } catch {}
    throw "Obscura did not connect$target within $Seconds s.$(if ($lastError) { " Last error: $lastError." })$hint"
}

# Does this computer still send through Obscura's adapter? Asks only which address it would use: nothing is sent.
function Test-TunnelRoute {
    $socket = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::InterNetwork,[Net.Sockets.SocketType]::Dgram,[Net.Sockets.ProtocolType]::Udp)
    try {
        $socket.Connect([Net.IPAddress]'1.1.1.1',443)
        $from = [string]$socket.LocalEndPoint.Address
        foreach ($card in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ("$($card.Name) $($card.Description)" -match 'obscura' -and $from -in @($card.GetIPProperties().UnicastAddresses | ForEach-Object { [string]$_.Address })) { return $true }
        }
        return $false
    } catch { return $false } finally { $socket.Dispose() }
}

function Wait-ObscuraDisconnected([int]$Seconds=20) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $now = $null
    do {
        if ($now) { Wait-ObscuraChange $now.Version 400 }
        $now = Get-ObscuraState
        if ($now.State -eq 'disconnected') {
            # Its routes go a moment later. Anything sent before that goes into the closed tunnel and hangs, up to 10 seconds.
            Start-Sleep -Milliseconds 400
            for ($i=0; $i -lt 40 -and (Test-TunnelRoute); $i++) { Start-Sleep -Milliseconds 50 }
            return
        }
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    throw "Obscura did not disconnect within $Seconds s."
}

function Invoke-Disconnect {
    try { Set-ObscuraTunnel $null $false; Wait-ObscuraDisconnected }
    catch {
        # Without its service there is no tunnel, so that is disconnected too. Otherwise nobody knows, and the block stays.
        $why = $_.Exception.Message
        $service = Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue
        if ($service -and $service.Status -ne 'Stopped') {
            throw "$why$(if ((Get-KillSwitch).on) { ' The kill switch may still block the internet. Turn it off if you cannot get online.' })"
        }
    }
    try { Sync-LanRoutes $false } catch { Write-Warning $_.Exception.Message }
    # You asked to disconnect, so normal traffic may flow again. The kill switch returns with the next connection.
    if ((Get-KillSwitch).on) {
        try { Clear-KillSwitchFilters }
        catch { throw "Disconnected, but the kill switch still blocks the internet. Turn it off, or restart Windows. $($_.Exception.Message)" }
    }
}

# Obscura only looks for another entry server on a new connection. Linux has its own versions of these two: disconnecting ends
# Obscura's kill switch there. Get-Detour comes before new rules, which can stop the connection in use.
function Get-Detour($Now) { '' }
function Close-OldRoute($Now,[string]$ExitId,[string]$Detour) { Set-ObscuraTunnel $null $false; Wait-ObscuraDisconnected }

# Same command the app sends when you press Connect, but with one specific exit server.
function Connect-ObscuraExit([string]$ExitId,[string]$ExitCountry) {
    # Check before updating the machine policy or interrupting a working tunnel.
    if ($StrictCountries) { Assert-StrictExit $ExitId $ExitCountry }
    $detour = if ($BothHops -or $SeparateCountries -or $StrictCountries -or $Policy.relay -or $Policy.only -or $Policy.exclude) { Get-Detour (Get-ObscuraState) }
    if ($SeparateCountries -or $StrictCountries) {
        $Policy = New-ConnectionPolicy (Get-BasePolicy $Policy) $ExitCountry $SeparateCountries $StrictCountries
        Set-RelayPolicy $Policy
        $script:RelayReady = $true
    }
    $again = $BothHops -or $SeparateCountries -or $StrictCountries -or $Policy.relay
    if ($again -or $Policy.only -or $Policy.exclude) {
        Initialize-RelayFilter
        $before = Get-ObscuraState
        # Asking Obscura for the current exit can leave its old first hop in place, also one that is no longer allowed.
        if ($before.State -eq 'connected' -and (($again -and $before.Exit.id -eq $ExitId) -or !(Test-Relay $Policy $before.Relay))) {
            Close-OldRoute $before $ExitId $detour
        }
    }
    Set-ObscuraTunnel @{exit=@{id=$ExitId}} $true -RankedExit
    # With country rules, the entry server and exit are checked as soon as it is connected, so nothing may delay that.
    if (!($Policy.split -or $Policy.strict -or $Policy.only -or $Policy.exclude -or $Policy.relay -or $Policy.skip)) { Initialize-NextStep }
    Wait-ObscuraConnected $ExitId
}

# "Find a new entry": the same rules, without the entry server in use and those skipped just before it. Once every
# server has been skipped, it starts over.
function Get-NewEntryPolicy($Rules,[string]$Current,$List) {
    if ($Rules.relay) { throw "Your rules always use entry server $($Rules.relay). Choose another one in the profile, or restore the defaults under Protection > Firewall." }
    $next = @{only=[string]$Rules.only; exclude=[string]$Rules.exclude}
    foreach ($field in 'split','strict','exitCountry','baseOnly','baseExclude') { if ($null -ne $Rules.$field) { $next.$field = $Rules.$field } }
    $all = @(@([string]$Rules.skip -split ',') + $Current | Where-Object { $_ } | Select-Object -Unique) -join ','
    foreach ($skip in $all,$Current) {
        $next.skip = $skip
        if (@($List | Where-Object { Test-Relay $next $_ }).Count) { return $next }
    }
    throw 'No other entry server fits your rules.'
}

# Keeps the exit. Obscura only looks for another first hop after a disconnect. If it finds none, the old one is put back.
function Invoke-NewEntry {
    $before = Get-ObscuraState
    if ($before.State -ne 'connected') { throw 'Connect first. Then Hopscura can move to another entry server.' }
    $id = [string]$before.Exit.id
    $rules = Read-RoutePolicy
    Write-Status 'lists' @{entry=$true}
    # Everything that needs the internet comes first.
    $list = @(Read-Json "$ObscuraApi/relays")
    $next = Get-NewEntryPolicy $rules ([string]$before.Relay.id) $list
    if ($rules.strict) { Assert-StrictExit $id $rules.exitCountry }
    $made = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
    $ProfileName = if ($made -and $made.exit -ceq $id) { [string]$made.profile } else { '' }
    $HostSet = ConvertTo-HostSet $(if ($made -and $made.exit -ceq $id) { $made.hosts })     # Kept for the next move.
    $same = $made -and $made.exit -ceq $id
    $Filter = @{Owned=($same -and $made.owned -eq $true)}
    Test-Cancel
    Write-Status 'connecting' @{entry=$true; server=[string]$before.Exit.provider_id; city=[string]$before.Exit.city_name}
    Write-Host "Leaving entry server $($before.Relay.id) ($($before.Relay.city_name)). The exit stays $($before.Exit.provider_id)."
    $selector = @{exit=@{id=$id}}
    $dropped = $false
    $detour = Get-Detour $before
    try {
        $Policy = $next
        Set-RelayPolicy $next $list
        $script:RelayReady = $true
        $dropped = $true
        Close-OldRoute $before $id $detour
        Set-ObscuraTunnel $selector $true -RankedExit
        $state = Wait-ObscuraConnected $id
    } catch {
        $why = $_.Exception.Message
        $cancelled = $_.Exception -is [OperationCanceledException]
        if (!$dropped) { throw }
        try {
            $CancelFile = ''
            Write-Status 'connecting' @{back=$true}
            $Policy = $rules
            Set-RelayPolicy $rules $list
            $script:RelayReady = $true
            Close-OldRoute $before $id $detour
            Set-ObscuraTunnel $selector $true -RankedExit
            $null = Wait-ObscuraConnected $id
            $null = Complete-Connection $id
        } catch { throw "Could not move to another entry server, or go back to the old one. Connect again. $why" }
        if ($cancelled) { throw [OperationCanceledException]::new('Cancelled.') }
        throw "Could not move to another entry server, so the old rules are back. $why"
    }
    Write-Host "Connected and verified  |  $(Format-ObscuraState $state)" -ForegroundColor Green
    $killError = Complete-Connection $id
    Write-Status 'connected' @{entry=$true; killError=$killError; exit=$id; server=[string]$state.Exit.provider_id; city=[string]$state.Exit.city_name
        country=([string]$state.Exit.country_code).ToUpperInvariant(); ms=$null; relay=[string]$state.Relay.id; relayCity=[string]$state.Relay.city_name}
}

# Remember the connection so it can be put back if a test is interrupted.
function Save-ObscuraTunnel {
    $s = Get-ObscuraState
    $selector = if ($s.TunnelArgs) { $s.TunnelArgs.exit } else { $s.LastExit }
    [pscustomobject]@{Active=($s.State -ne 'disconnected'); Selector=$selector; ExitId=$(if ($s.State -eq 'connected') { $s.Exit.id })}
}

function Restore-ObscuraTunnel($Saved) {
    try {
        if ($Saved.Active) {
            # Strict mode looks an exit up first, which fails without the internet. This one passed before, and the route is checked below.
            $known = $Policy.strict -and $Saved.ExitId
            $selector = if ($known) { @{exit=@{id=[string]$Saved.ExitId}} } else { $Saved.Selector }
            Set-ObscuraTunnel $selector $true -RankedExit:([bool]$known)
            $s = Wait-ObscuraConnected $null
            Close-OutsideConnection
            Write-Host "Restored: $(Format-ObscuraState $s)" -ForegroundColor Green
        } else {
            Set-ObscuraTunnel $null $false
            Write-Host 'Restored: disconnected, as before.' -ForegroundColor Green
        }
    } catch { Write-Warning "Could not restore the previous connection: $($_.Exception.Message) Check Obscura." }
}

# Back to the rules and the connection from before. Needs no internet, and a problem with the rules must not keep the VPN down.
function Undo-Connection($Saved) {
    $CancelFile = ''
    $before = $script:RulesBefore
    $Policy = if ($before) { $before.policy } else { Read-RoutePolicy }
    if ($before) {
        try { Set-RelayPolicy $Policy $null $before.blocks }
        catch { Write-Warning "Your earlier entry server rules could not be put back: $($_.Exception.Message)" }
    }
    $script:RelayReady = $true
    if ($Saved.Active) { Write-Status 'connecting' @{back=$true} } else { Write-Status 'disconnecting' }
    Restore-ObscuraTunnel $Saved
}

# After Undo-Connection: nothing when everything is as it was, otherwise what to tell the user.
function Get-UndoProblem($Saved) {
    if ($Saved.Active -and !$Saved.ExitId) { return }     # It was still connecting, so there is nothing to compare with.
    for ($try=1; $try -le 6; $try++) {
        $now = try { Get-ObscuraState } catch {}
        if ($Saved.ExitId) { if ($now.State -eq 'connected' -and $now.Exit.id -eq $Saved.ExitId) { return } }
        elseif ($now.State -eq 'disconnected') { return }
        Start-Sleep -Milliseconds 400
    }
    if ($Saved.ExitId) { return 'Your earlier connection could not be put back. Connect again.' }
    return 'Hopscura could not disconnect again. Check Obscura.'
}

function Invoke-ObscuraReconnect {
    $saved = Save-ObscuraTunnel
    if (!$saved.Active) { Write-Host 'Obscura is disconnected. Changes apply on the next connect.'; return }
    Write-Host 'Reconnecting Obscura...'
    $currentRules = Read-RoutePolicy
    $selector = $saved.Selector
    if ($currentRules.strict) {
        # Every check comes first: with the kill switch on, nothing can be looked up while the VPN is down.
        Assert-StrictExit $selector.exit.id $currentRules.exitCountry
        $selector = @{exit=@{id=[string]$selector.exit.id}}
        Set-RelayPolicy $currentRules
        $script:RelayReady = $true
    }
    $Policy = $currentRules
    $before = Get-ObscuraState
    $detour = Get-Detour $before
    Initialize-RelayFilter
    Test-Cancel
    $CancelFile = ''                             # From here, going back and going on are the same thing.
    $s = $null
    for ($try=1; !$s; $try++) {
        try {
            Close-OldRoute $before ([string]$before.Exit.id) $detour
            Set-ObscuraTunnel $selector $true -RankedExit:([bool]$currentRules.strict)
            $s = Wait-ObscuraConnected $null
        } catch {
            if ($try -ge 2) { throw "Obscura could not reconnect. Connect again. $($_.Exception.Message)" }
            Write-Warning "$($_.Exception.Message) Trying once more..."
        }
    }
    Close-OutsideConnection
    Write-Host "Reconnected: $(Format-ObscuraState $s)" -ForegroundColor Green
    return $s
}

# ============================================================================================
# Obscura's own relay measurements, from the service log
# ============================================================================================
# Each connect, the service races every relay and logs "relay X port P min rtt is Nms", then "selected relay".
function Get-LastRelayRace([datetime]$Since = [datetime]::MinValue) {
    $toTime = { param($Text) [datetime]::Parse($Text,[Globalization.CultureInfo]::InvariantCulture).ToLocalTime() }
    try {
        if (!(Test-Path -LiteralPath $ServiceLog)) { return }
        $stream = [IO.FileStream]::new($ServiceLog,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]'ReadWrite,Delete')
        try {
            # The log grows to 10 MB. Read it from the end, 1 MB at a time, and stop once the whole race is there.
            $text = ''; $start = $stream.Length; $found = $false
            while ($start -gt 0) {
                $size = [int][math]::Min(1MB,$start); $start -= $size
                $null = $stream.Seek($start,[IO.SeekOrigin]::Begin)
                $text = [Text.Encoding]::GetEncoding(28591).GetString((Read-PipeBytes $stream $size)) + $text
                $at = $text.LastIndexOf('"message_id":"Xdbn2PYb"',[StringComparison]::Ordinal)
                if ($at -ge 0) {
                    $found = $true
                    if ($text.LastIndexOf('"message_id":"eech6Ier"',$at,[StringComparison]::Ordinal) -ge 0) { break }
                } else {
                    # Everything before this is older still.
                    if ($text -match '"timestamp":"([^"]+)"' -and (& $toTime $Matches[1]) -lt $Since) { return }
                    $cut = $text.IndexOf([char]10)       # The first line may be cut in half. Keep that half for the next round.
                    if ($cut -ge 0) { $text = $text.Substring(0,$cut) }
                }
            }
        } finally { $stream.Dispose() }
    } catch { return }
    if (!$found) { return }
    $lines = $text -split "`n"
    for ($i = $lines.Count-1; $i -ge 0; $i--) {
        if ($lines[$i] -notmatch '"message_id":"Xdbn2PYb"') { continue }
        $time = [datetime]::MinValue
        if ($lines[$i] -match '"timestamp":"([^"]+)"') { $time = & $toTime $Matches[1] }
        if ($time -lt $Since) { return }
        $chosen = if ($lines[$i] -match '"relay\.id":"([^"]+)"') { $Matches[1] }
        $port = if ($lines[$i] -match '"relay\.port":"?(\d{1,5})\b') { [int]$Matches[1] }
        $rtt = @{}
        for ($j = $i-1; $j -ge 0; $j--) {
            if ($lines[$j] -match '"message_id":"eech6Ier"') { break }
            if ($lines[$j] -match 'relay (\S+) port \d+ min rtt is (\d+)ms') {
                $id = $Matches[1]; $ms = [int]$Matches[2]
                if (!$rtt.ContainsKey($id) -or $ms -lt $rtt[$id]) { $rtt[$id] = $ms }
            }
        }
        $list = @($rtt.GetEnumerator() | Sort-Object Value,Name | ForEach-Object { [pscustomobject]@{Relay=$_.Name; Ms=$_.Value} })
        return [pscustomobject]@{Chosen=$chosen; Port=$port; Time=$time; Relays=$list}
    }
}

# What Obscura measured to each entry server, for the list in the app. Servers it was not allowed to use keep their last time.
function Save-EntryTimings($Race) {
    $rows = @($Race.Relays | Where-Object { $_ -and [string]$_.Relay -match '\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z' })
    if (!$rows.Count) { return }
    $time = ([DateTimeOffset]$Race.Time).ToUnixTimeMilliseconds()
    $new = @($rows | ForEach-Object { @{id=[string]$_.Relay; ms=[int]$_.Ms; t=$time} })
    $old = @(Read-LocalList 'EntryTimings' | Where-Object { $_ -and [string]$_.id -notin $rows.Relay -and $time-[long]$_.t -lt 604800000 })
    Save-LocalValue 'EntryTimings' (ConvertTo-Json -InputObject @($new + $old | Select-Object -First 150) -Compress)
}

function Format-RelayRace($Race,[int]$Count=4) {
    if (!$Race -or !$Race.Relays.Count) { return 'no relay timings found in the Obscura log' }
    (@($Race.Relays | Select-Object -First $Count | ForEach-Object {
        "$($_.Relay) $($_.Ms) ms" + $(if ($_.Relay -eq $Race.Chosen) { ' (chosen)' } else { '' })
    }) -join ', ')
}

# ============================================================================================
# Measurements through the tunnel
# ============================================================================================
function Get-TunnelSource {
    $adapter = Get-NetAdapter -ErrorAction SilentlyContinue |
        Where-Object { $_.Status -eq 'Up' -and ($_.InterfaceDescription -like 'Obscura*' -or $_.Name -like 'Obscura*') } |
        Select-Object -First 1
    if (!$adapter) { throw 'The Obscura tunnel adapter is not up.' }
    $ip = Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1
    if (!$ip) { throw 'The Obscura tunnel adapter has no IPv4 address.' }
    return $ip.IPAddress
}

# One new TCP connection to Cloudflare, forced out through the Obscura tunnel.
function Read-TunnelSample([string]$Source) {
    $trace = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 4 --max-time 8 --write-out '\nseconds=%{time_connect}\n' 'https://1.1.1.1/cdn-cgi/trace'
    if ($LASTEXITCODE -ne 0) { return }
    $timing = $trace | Where-Object { $_ -match '^seconds=[0-9.]+$' } | Select-Object -First 1
    if (!$timing) { return }
    $ms = [double]::Parse($timing.Substring(8),[Globalization.CultureInfo]::InvariantCulture)*1000
    if ($ms -le 0) { return }
    $loc = ($trace | Where-Object { $_ -like 'loc=*' } | Select-Object -First 1) -replace '^loc=',''
    [pscustomobject]@{Ms=$ms; Loc=$loc}
}

function Get-Mbps([double]$Bytes,[double]$Seconds) {
    if ($Bytes -le 0 -or $Seconds -le 0) { return }
    $rate = $Bytes*8/1e6/$Seconds
    return [math]::Round($rate,$(if ($rate -lt 10) { 1 } else { 0 }))
}

# curl's "bytes start end". A transfer cut off by the time limit (28) still says how fast it was.
function Read-CurlRate([int]$Code,$Text) {
    $n = @(([string]$Text).Trim() -split ' ' | ForEach-Object { $v = 0.0; if ([double]::TryParse($_,'Float',[Globalization.CultureInfo]::InvariantCulture,[ref]$v)) { $v } })
    if ($Code -notin 0,28 -or $n.Count -ne 3) { return }
    return Get-Mbps $n[0] ($n[2]-$n[1])
}

# Download from Cloudflare's speed test through the tunnel. Returns Mbps, without counting the time to connect.
function Read-TunnelSpeed([string]$Source,[int]$MB) {
    $bytes = [int64]$MB * 1000000
    $out = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 5 --max-time 30 -o NUL --write-out '%{size_download} %{time_starttransfer} %{time_total}' "https://speed.cloudflare.com/__down?bytes=$bytes"
    return Read-CurlRate $LASTEXITCODE $out
}

function Read-TunnelUpload([string]$Source,[int]$MB) {
    $file = [IO.Path]::GetTempFileName()
    try {
        $data = New-Object byte[] ($MB*1000000); (New-Object Random).NextBytes($data); [IO.File]::WriteAllBytes($file,$data)
        $out = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 5 --max-time 30 -H 'Expect:' -H 'Content-Type: application/octet-stream' --data-binary "@$file" -o NUL --write-out '%{size_upload} %{time_pretransfer} %{time_total}' 'https://speed.cloudflare.com/__up'
        return Read-CurlRate $LASTEXITCODE $out
    } finally { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
}

# The current exit, without reconnecting.
function Invoke-SpeedTest {
    $state = Get-ObscuraState
    if ($state.State -ne 'connected') { throw 'Connect first' }
    $source = Get-TunnelSource
    $where = @{server=[string]$state.Exit.provider_id; city=[string]$state.Exit.city_name}
    Write-Status 'speedtest' ($where + @{step='latency'})
    $got = @(foreach ($i in 1..6) { Test-Cancel; $s = Read-TunnelSample $source; if ($i -gt 1) { if ($s) { $s.Ms } else { $null } } })
    Write-Status 'speedtest' ($where + @{step='download'}); Test-Cancel
    $down = Read-TunnelSpeed $source 25
    Write-Status 'speedtest' ($where + @{step='upload'}); Test-Cancel
    $up = Read-TunnelUpload $source 10
    $after = Get-ObscuraState
    if ($after.State -ne 'connected' -or $after.Exit.id -ne $state.Exit.id) { throw 'The connection changed during the test. Try again.' }
    if ($null -eq $down -and $null -eq $up) { throw 'The speed test server did not answer. It may be refusing this exit.' }
    $sample = New-RouteSample $state $got
    $sample | Add-Member -NotePropertyMembers @{down=$down; up=$up}
    Add-Benchmark $sample
    $text = "$($where.server): $(if ($null -ne $down) { "$down Mbps down" } else { 'download failed' }), $(if ($null -ne $up) { "$up Mbps up" } else { 'upload failed' })"
    Write-Host $text -ForegroundColor Green
    Write-Status 'speed' ($where + @{down=$down; up=$up; ms=$sample.ms; text=$text})
}

# ============================================================================================
# Ranking
# ============================================================================================
# Skips exits that were slow in the last 30 minutes, unless that would leave none.
function Get-LearnedOrder($Rows,$Servers,[long]$Now,[hashtable]$Hours = @{}) {
    $scores = @{}
    foreach ($entry in $Servers.PSObject.Properties) {
        if ($entry.Name -match '^[a-z0-9-]{3,64}$') { $scores[$entry.Name] = $entry.Value }
    }
    $resting = { param($Row) $scores[$Row.Exit.ID] -and [long]$scores[$Row.Exit.ID].until -gt $Now }
    $skip = @($Rows | Where-Object { !(& $resting $_) }).Count -gt 0
    foreach ($row in $Rows) {
        $stat = $scores[$row.Exit.ID]
        if ($skip -and (& $resting $row)) { continue }
        $score = if ($null -eq $row.Total) { [double]::PositiveInfinity } else { $row.Total }
        if ($stat -and $stat.count -ge 3 -and $Now - [long]$stat.last -lt 604800000 -and $stat.avg -gt 0) {
            $score = if ($null -eq $row.Total) { [double]$stat.avg } else { 0.65*$score + 0.35*[double]$stat.avg }
        }
        # This time of day says more than the overall average.
        $part = if ($row.Exit.Server) { $Hours[[string]$row.Exit.Server] }
        if ($part) {
            if ($null -ne $row.Total) { $score = 0.65*$row.Total + 0.35*$part.ms }
            else { $score = if ($part.busy) { [double]::PositiveInfinity } else { $part.ms } }
        }
        $row | Add-Member -NotePropertyName Score -NotePropertyValue $score -PassThru -Force
    }
}

# "Find a new exit": leave out the current exit and those measured in the last 30 minutes, as long as something is left.
# When all have been used, take those used longest ago. Otherwise a small city would swap between its two fastest.
function Select-NewExit($Exits) {
    $current = if ($Control) { try { [string](Get-ObscuraState).Exit.provider_id } catch {} }
    $since = [DateTimeOffset]::Now.AddMinutes(-30).ToUnixTimeMilliseconds()
    $used = @{}
    foreach ($sample in @(Read-RouteSamples)) { if ([long]$sample.time -gt [long]$used[[string]$sample.exit]) { $used[[string]$sample.exit] = [long]$sample.time } }
    $others = @($Exits | Where-Object { $_.Server -ne $current })
    if (!$others.Count) { return $Exits }
    $new = @($others | Where-Object { [long]$used[[string]$_.Server] -le $since })
    if ($new.Count) { return $new }
    return $others | Sort-Object { $used[[string]$_.Server] } | Select-Object -First $(if ($SameCity) { 1 } else { 3 })
}

# After two rounds of pings: the addresses that can still win. The other exits are too far away, or missed too many pings to count.
# Far more stay than are ever shown: the nearest exits, the best ones of each of the nearest cities, and those with a history, which
# counts in the ranking. All entry servers stay.
function Select-PingTarget($Relays,$Exits,$Targets,[int]$MinReplies,[string[]]$Known) {
    $alive = { $Targets[$_.IP].Count -and $Targets[$_.IP].Count -ge $MinReplies }
    $near = @($Exits | Where-Object $alive | Sort-Object { ($Targets[$_.IP] | Measure-Object -Minimum).Minimum })
    $cities = @{}
    $kept = @(for ($i=0; $i -lt $near.Count; $i++) {
        $city = "$($near[$i].Code)|$($near[$i].City)"
        if (!$cities.ContainsKey($city)) { $cities[$city] = @{order=$cities.Count; seen=0} }
        $cities[$city].seen++
        if ($i -lt [math]::Max(150,30*$Top) -or $near[$i].ID -in $Known -or $near[$i].Server -in $Known -or
            ($cities[$city].order -lt 10+2*$Top -and $cities[$city].seen -le [math]::Max(4,2*$MaxPerCity))) { $near[$i].IP }
    })
    @($Relays | Where-Object $alive | ForEach-Object { $_.IP }) + $kept | Select-Object -Unique
}

function Get-Ranking([bool]$WantLocal) {
    Write-Host 'Reading the entry server and exit lists...'
    Write-Status 'lists'
    if ($Policy.split) { $Policy = Get-BasePolicy $Policy }
    $script:CatalogOffline = $false
    Start-ListDownload "$ObscuraApi/relays","$ObscuraApi/exits2",$MullvadApi
    $relayList = @(Read-Catalog "$ObscuraApi/relays" 'relays')
    $exitList = @((Read-Catalog "$ObscuraApi/exits2" 'exits').exits)
    Write-Host 'Reading Mullvad server details and city coordinates...'
    $mullvad = Read-Catalog $MullvadApi 'mullvad'
    $hosts = @{}
    foreach ($m in $mullvad.wireguard.relays) { $hosts[[string]$m.hostname] = $m }
    $onlyHosts = ConvertTo-HostSet $Filter.Provider
    Assert-KnownHost (@($onlyHosts) + @($HostSet) | Where-Object { $_ }) $mullvad.wireguard.relays
    $place = {
        param($Country,$City)
        $loc = $mullvad.locations."$(([string]$Country).ToLowerInvariant())-$(([string]$City).ToLowerInvariant())"
        if ($loc) { [pscustomobject]@{Lat=[double]$loc.latitude;Lon=[double]$loc.longitude} }
    }

    $targets = @{}
    $relays = @(foreach ($r in $relayList) {
        if (!(Test-Relay $Policy $r)) { continue }
        $ip = [string]$r.ip_v4
        if (!(Test-PublicAddress $ip)) { continue }
        $targets[$ip] = [Collections.Generic.List[int]]::new()
        [pscustomobject]@{ID=[string]$r.id; City=[string]$r.city_name; Code=([string]$r.country_code).ToUpperInvariant()
            Place=(& $place $r.country_code $r.city_code); IP=$ip; Ping=$null; Replies=0}
    })
    if ($SameCity) {
        # The list has the city code. The connection's own copy is only used if the server has just left the list.
        $here = $exitList | Where-Object { $_.id -eq $CityNow.id } | Select-Object -First 1
        if (!$here) { $here = $CityNow }
    }
    $skipped = 0
    $filtered = 0
    $exits = @(foreach ($x in $exitList) {
        $code = ([string]$x.country_code).ToUpperInvariant()
        if ($InheritedCountry -and $code -ne $InheritedCountry) { continue }
        if ($SameCity -and ($x.id -eq $here.id -or $code -ne $here.country_code -or [string]$x.city_code -ne [string]$here.city_code)) { continue }
        if ($IncludeSet.Count) { if (!$IncludeSet.Contains($code)) { continue } }
        elseif ($BothHops) { if ($code -notmatch '^[A-Z]{2}$') { continue } }
        elseif (!$SameCity -and ($code -eq $OriginCode) -ne $WantLocal) { continue }
        if ($ExcludeSet.Contains($code)) { continue }
        if ($SeparateCountries -and ($code -notmatch '^[A-Z]{2}$' -or $Policy.only -eq $code -or ($Policy.relay -and $relays.Count -and $relays[0].Code -eq $code))) { continue }
        $m = $hosts[[string]$x.provider_id]
        $ip = if ($m) { [string]$m.ipv4_addr_in }
        if (!$m -or !$m.active -or !(Test-PublicAddress $ip)) { $skipped++; continue }
        if (($Filter.Owned -and !$m.owned) -or
            ($onlyHosts.Count -and !$onlyHosts.Contains([string]$m.provider)) -or
            # An exit without a known company may be at the one to avoid.
            ($HostSet.Count -and (!$m.provider -or $HostSet.Contains([string]$m.provider)))) { $filtered++; continue }
        if (!$targets.ContainsKey($ip)) { $targets[$ip] = [Collections.Generic.List[int]]::new() }
        [pscustomobject]@{ID=[string]$x.id; Server=[string]$x.provider_id; City=[string]$x.city_name; Code=$code
            Country=(Get-CountryName $code); Place=(& $place $x.country_code $x.city_code); IP=$ip
            Owned=[bool]$m.owned; Ram=[bool]$m.stboot; Host=[string]$m.provider; Ping=$null; Replies=0}
    })
    if (!$relays.Count -and $Policy.relay) { throw "Entry server $($Policy.relay) is not available, or your country rules do not allow it. Choose another." }
    if (!$relays.Count) { throw 'Obscura returned no usable entry servers.' }
    $side = if ($WantLocal) { 'in' } else { 'outside' }
    $placeName = $Origin.EnglishName
    if ($BothHops) { $side = 'in'; $placeName = 'any country' }
    if ($IncludeSet.Count) { $side = 'in'; $placeName = (@($IncludeSet | Sort-Object | ForEach-Object { Get-CountryName $_ }) -join ', ') }
    if ($ExcludeSet.Count) { $placeName += " (not $((@($ExcludeSet | Sort-Object) -join ', ')))" }
    if ($SameCity -and !$exits.Count) { throw "No other server in $($here.city_name) fits your choices. $(Format-ExitLimits) Use Find a new exit to change city." -replace '  ',' ' }
    if (!$exits.Count) {
        # Every other country was left out above, so the reasons below would be wrong.
        if ($InheritedCountry) { throw "Strict mode keeps your exit in $(Get-CountryName $InheritedCountry), and no exit there fits this choice. $(if ($filtered) { Format-ExitLimits }) To change country, connect with a profile or My settings." -replace '  ',' ' }
        if ($IncludeSet.Count) { throw "Obscura has no Mullvad exits in $placeName that match. $(if ($filtered) { Format-ExitLimits })".Trim() }
        if ($WantLocal -and !$filtered) { throw "Obscura has no Mullvad exits in $($Origin.EnglishName). Choose 'Fastest exits outside $($Origin.EnglishName)' instead." }
        throw "No exits $side $placeName match. $filtered removed by filters. $(Format-ExitLimits)".Trim()
    }
    if ($NewExit -or $SameCity) { $exits = @(Select-NewExit $exits) }
    if ($Learned -or $PrivacyMode) {
        $historyFile = Join-Path $env:LOCALAPPDATA 'Hopscura\sessions.json'
        $history = if (Test-Path -LiteralPath $historyFile) { try { [IO.File]::ReadAllText($historyFile) | ConvertFrom-Json } catch {} }
        $servers = if ($history.servers) { $history.servers } else { [pscustomobject]@{} }
        $hourly = @{}
        if ((Read-LocalText 'HourRanking') -ne '0') { try { $hourly = Get-HourScores @(Read-LocalList 'ExitHours') (Get-Date) } catch {} }
    }
    if ($PrivacyMode) {
        Write-Host 'Privacy Mode: no direct pings. Recent tunnel history first, then nearest to your Windows region.'
        $relay = @{ID='automatic'}
        # Distance from the middle of the home country's cities. Nothing is sent to work it out.
        $cities = @(if ($mullvad.locations -and $OriginCode) {
            $mullvad.locations.PSObject.Properties | Where-Object { $_.Name -like "$OriginCode-*" } | ForEach-Object { $_.Value }
        })
        $lat = ($cities | Measure-Object latitude -Average).Average
        $lon = ($cities | Measure-Object longitude -Average).Average
        $ranked = @(foreach ($x in $exits) {
            $km = if ($cities.Count -and $x.Place) { [math]::Round((Get-DistanceKm $lat $lon $x.Place.Lat $x.Place.Lon)) } else { [double]::PositiveInfinity }
            [pscustomobject]@{Exit=$x; Leg=$null; Total=$null; Km=$km}
        })
        $ordered = @($ranked | Sort-Object Km,{ $_.Exit.Server })
    } else {
        $addresses = [string[]]@($targets.Keys)

        $source = Get-PhysicalAdapter
        if ($source) { Write-Host "Pinging from $($source.Name) ($($source.IP)), outside any VPN tunnel." }
        else { Write-Warning 'No physical adapter with a default route found. Pings use the normal route, which may be a VPN tunnel.' }
        Write-Host "$($relays.Count) entry servers, $($exits.Count) exits ($skipped inactive, $filtered filtered out). Pinging $($addresses.Count) addresses."
        $sourceIp = if ($source) { $source.IP } else { $null }
        Write-Status 'ping' @{round=0; of=$Samples; count=$addresses.Count}
        Initialize-Ping
        $needed = [math]::Ceiling(0.8*$Samples)
        $pinged = $exits.Count
        $known = @(if ($Learned) { $servers.PSObject.Properties | ForEach-Object { $_.Name }; $hourly.Keys })
        for ($round=1; $round -le $Samples; $round++) {
            Test-Cancel
            Write-Host "Ping round $round of $Samples"
            $rtt = [ObscuraIcmp]::Ping($sourceIp,$addresses,$TimeoutMs,64)
            for ($i=0; $i -lt $addresses.Count; $i++) { if ($rtt[$i] -ge 0) { $targets[$addresses[$i]].Add($rtt[$i]) } }
            if ($StatusFile) {
                $low = $exits | ForEach-Object { $v = $targets[$_.IP]; if ($v.Count) { [pscustomobject]@{X=$_; Ms=($v | Measure-Object -Minimum).Minimum} } } |
                    Sort-Object Ms | Select-Object -First 1
                if ($low) { Write-Status 'ping' @{round=$round; of=$Samples; count=$addresses.Count; ms=[int]$low.Ms; server=$low.X.Server; city=$low.X.City} }
                else { Write-Status 'ping' @{round=$round; of=$Samples; count=$addresses.Count} }
            }
            if ($round -eq 2 -and $Samples -gt 2) {
                $addresses = [string[]]@(Select-PingTarget $relays $exits $targets ($needed-$Samples+2) $known)
                $pinged = @($exits | Where-Object { $_.IP -in $addresses }).Count
                if (!$addresses.Count) { break }
            }
        }
        foreach ($n in @($relays) + @($exits)) {
            $values = $targets[$n.IP]
            $n.Replies = $values.Count
            if ($values.Count -ge $needed) { $n.Ping = Get-Median $values }
        }

        # Entry relay. Obscura races every relay and keeps the fastest handshake: use its own last race when recent.
        $live = @($relays | Where-Object { $null -ne $_.Ping } | Sort-Object Ping,ID)
        if (!$live.Count) { throw 'No entry server answered reliably. ICMP may be blocked on this connection.' }
        $race = if ($Admin) { Get-LastRelayRace ((Get-Date).AddMinutes(-30)) }
        $relay = $live[0]
        $basis = 'fastest ping'
        if ($race -and $race.Chosen) {
            $logged = $live | Where-Object { $_.ID -eq $race.Chosen } | Select-Object -First 1
            if ($logged) { $relay = $logged; $basis = "Obscura's last relay race at $($race.Time.ToString('HH:mm'))" }
        }
        if (!$relay.Place) { throw "No coordinates for the entry server city $($relay.City)." }
        Write-Host "`nEntry servers. Obscura picks the fastest itself." -ForegroundColor Cyan
        $live | Select-Object -First 4 | ForEach-Object {
            $logMs = if ($race) { ($race.Relays | Where-Object Relay -eq $_.ID | Select-Object -First 1).Ms }
            [pscustomobject]@{Relay=$_.ID; City=$_.City; Ping="$($_.Ping) ms"; 'Obscura measured'=$(if ($null -ne $logMs) { "$logMs ms" } else { '-' })
                Replies="$($_.Replies)/$Samples"}
        } | Format-Table -AutoSize | Out-Host
        Write-Host "Expected entry server: $($relay.ID), from $basis."

        # Relay -> exit cannot be measured from outside the tunnel. Estimate two ways, keep the larger:
        #  distance (1 ms + 0.015 ms per km) and the triangle bound (your exit ping minus your relay ping).
        $ranked = @(foreach ($x in $exits) {
            if ($null -eq $x.Ping -or !$x.Place) { continue }
            $candidate = $relay
            if ($SeparateCountries -and $x.Code -eq $relay.Code) {
                $candidate = $live | Where-Object { $_.Place -and $_.Code -ne $x.Code } | Select-Object -First 1
                if (!$candidate) { continue }
            }
            $km = Get-DistanceKm $candidate.Place.Lat $candidate.Place.Lon $x.Place.Lat $x.Place.Lon
            $leg = [math]::Max(1.0 + 0.015*$km, [double]($x.Ping - $candidate.Ping))
            [pscustomobject]@{Exit=$x; Leg=[math]::Round($leg,0); Total=[math]::Round($candidate.Ping + $leg,0); Via=$candidate.ID}
        })
        if (!$ranked.Count) { throw 'No Mullvad exit answered reliably. ICMP may be blocked on this connection.' }
        $ordered = @($ranked | Sort-Object Total,@{Expression={$_.Exit.Ping}},@{Expression={$_.Exit.Server}})
    }
    if ($Learned -or $PrivacyMode) {
        $ordered = @(Get-LearnedOrder $ordered $servers ([DateTimeOffset]::Now.ToUnixTimeMilliseconds()) $hourly | Sort-Object Score,Total,Km,{ $_.Exit.Server })
    }
    if ($Filter.MaxPerCity -gt 0) {
        $perCity = @{}
        $ordered = @(foreach ($r in $ordered) {
            $k = "$($r.Exit.Code)|$($r.Exit.City)"
            $perCity[$k] = 1 + [int]$perCity[$k]
            if ($perCity[$k] -le $Filter.MaxPerCity) { $r }
        })
    }
    $best = @($ordered | Select-Object -First $Top)
    Write-Status 'ranked' @{server=$best[0].Exit.Server; city=$best[0].Exit.City; country=$best[0].Exit.Code; ms=$best[0].Total
        relay=$relay.ID; count=$best.Count}
    if ($PrivacyMode) {
        $best | ForEach-Object -Begin { $i=0 } -Process {
            $i++
            [pscustomobject]@{Rank=$i; Server=$_.Exit.Server; City=$_.Exit.City; Country=$_.Exit.Country}
        } | Format-Table -AutoSize | Out-Host
    } else {
        Write-Host "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') | $($ranked.Count) of $pinged exits answered at least 80% of pings.$(if ($pinged -lt $exits.Count) { " $($exits.Count-$pinged) others were too far away or did not answer." })"
        Write-Host "`nTop $Top exits $side $placeName  |  via entry server $($relay.ID) ($($relay.City), $($relay.Ping) ms)" -ForegroundColor Cyan
        $index = 0
        $best | ForEach-Object {
            $index++
            [pscustomobject]@{Rank=$index; Relay=$_.Via; Estimate="$($_.Total) ms"; 'Relay->Exit'="$($_.Leg) ms"; Direct="$($_.Exit.Ping) ms"
                Server=$_.Exit.Server; City=$_.Exit.City; Country=$_.Exit.Country
                Hosting="$($_.Exit.Host)$(if ($_.Exit.Owned) { ', owned' })$(if ($_.Exit.Ram) { ', RAM' })"}
        } | Format-Table -AutoSize -Wrap | Out-Host
        if ($best.Count -lt $Top) { Write-Host "Only $($best.Count) available." -ForegroundColor Yellow }
        Write-Host "Estimate = your ping to $($relay.ID) + the estimated leg from entry server to exit. Direct = your own ping to the exit."
        Write-Host "Max $(if ($Filter.MaxPerCity) { $Filter.MaxPerCity } else { 'unlimited' }) per city. 'owned' = Mullvad-owned hardware, 'RAM' = runs from RAM only."
    }
    if ($ResultFile) {
        $rows = @(foreach ($r in $best) { [ordered]@{id=$r.Exit.ID; server=$r.Exit.Server; city=$r.Exit.City; country=$r.Exit.Code
            ms=$r.Total; direct=$r.Exit.Ping; host=$r.Exit.Host; owned=$r.Exit.Owned; ram=$r.Exit.Ram} })
        $json = ConvertTo-Json @{time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); relay=$relay.ID; exits=$rows} -Depth 4 -Compress
        try { Write-WholeFile $ResultFile $json } catch { Write-Warning "Could not write ${ResultFile}: $($_.Exception.Message)" }
    }
    return [pscustomobject]@{Best=$best; Relay=$relay}
}

# ============================================================================================
# Exit test through the tunnel: interleaved rounds, jitter, failures, speed. Restores on interrupt.
# ============================================================================================
function Invoke-ExitTest($Rows) {
    $script:TestBest = $null; $script:TestBestServer = $null
    if ($CompareRoutes) { $Rounds=1; $SpeedMB=$(if ($CompareSpeed) { 25 } else { 0 }); $PerVisit=5; $Rows=@($Rows | Select-Object -First 3) }
    $n = $Rows.Count
    $speedNote = if ($SpeedMB -gt 0) { ", plus a $SpeedMB MB download each in the last round" } else { '' }
    Write-Host "`nTEST  |  $n exits x $Rounds rounds  |  warm-up + $PerVisit new TCP connections to Cloudflare 1.1.1.1:443 per visit$speedNote" -ForegroundColor Cyan
    Write-Host 'Rounds visit the exits in a rotating order so short-lived network changes affect them equally.'
    Write-Host "Obscura reconnects for every visit, so your connection drops briefly each time. Ctrl+C restores your previous connection."
    $saved = Save-ObscuraTunnel
    $script:RulesBefore = $null
    $completed = $false
    $problem = $null
    $stats = @{}
    foreach ($row in $Rows) {
        $stats[$row.Exit.ID] = [pscustomobject]@{Exit=$row.Exit; Ms=[Collections.Generic.List[double]]::new()
            Jitter=[Collections.Generic.List[double]]::new(); Attempts=0; Fails=0; Relays=[Collections.Generic.List[string]]::new(); Speed=$null}
    }
    try {
        for ($round=1; $round -le $Rounds; $round++) {
            for ($i=0; $i -lt $n; $i++) {
                Test-Cancel
                $row = $Rows[($i + $round - 1) % $n]
                $st = $stats[$row.Exit.ID]
                Write-Host "[Round $round/$Rounds, $($i+1)/$n] $($row.Exit.Server) ($($row.Exit.City))" -ForegroundColor Yellow -NoNewline
                Write-Status 'test' @{round=$round; rounds=$Rounds; visit=$i+1; of=$n; server=$row.Exit.Server; city=$row.Exit.City
                    best=$script:TestBest; bestServer=$script:TestBestServer}
                $visitStart = Get-Date
                try {
                    $state = Connect-ObscuraExit $row.Exit.ID $row.Exit.Code
                    $source = Get-TunnelSource
                    $warm = $null
                    for ($w=1; $w -le 3 -and !$warm; $w++) { $warm = Read-TunnelSample $source; if (!$warm) { Start-Sleep -Milliseconds 700 } }
                    if (!$warm) { throw 'no traffic got through after connecting' }
                } catch {
                    if ($_.Exception -is [OperationCanceledException]) { throw }
                    Write-Host ''
                    Write-Warning "  visit failed: $($_.Exception.Message)"
                    $st.Attempts += $PerVisit; $st.Fails += $PerVisit
                    continue
                }
                $st.Relays.Add([string]$state.Relay.id)
                $prev = $null
                $got = @()
                for ($k=1; $k -le $PerVisit; $k++) {
                    $st.Attempts++
                    $s = Read-TunnelSample $source
                    if ($s) {
                        $st.Ms.Add($s.Ms); $got += $s.Ms
                        if ($null -ne $prev) { $st.Jitter.Add([math]::Abs($s.Ms - $prev)) }
                        $prev = $s.Ms
                    } else { $st.Fails++; $got += $null }
                    Start-Sleep -Milliseconds 200
                }
                $after = Get-ObscuraState
                if ($after.State -ne 'connected' -or $after.Exit.id -ne $row.Exit.ID -or $after.Relay.id -ne $state.Relay.id) { throw 'The Obscura connection changed during the test. Stopping.' }
                $sample = New-RouteSample $state $got
                $speed = ''
                if ($round -eq $Rounds -and $SpeedMB -gt 0) {
                    $st.Speed = Read-TunnelSpeed $source $SpeedMB
                    $speed = if ($null -ne $st.Speed) { "  |  $($st.Speed) Mbps" } else { '  |  speed test failed' }
                    $up = if ($CompareSpeed) { Read-TunnelUpload $source 10 }
                    if ($null -ne $up) { $speed += " down, $up up" }
                    $sample | Add-Member -NotePropertyMembers @{down=$st.Speed; up=$up}
                }
                Add-Benchmark $sample
                $race = Get-LastRelayRace $visitStart.AddSeconds(-1)
                $relayNote = "relay $($state.Relay.id)"
                if ($race) { $own = $race.Relays | Where-Object Relay -eq $state.Relay.id | Select-Object -First 1; if ($own) { $relayNote += " ($($own.Ms) ms)" } }
                $shown = ($got | ForEach-Object { if ($null -eq $_) { 'fail' } else { '{0:F0}' -f $_ } }) -join ' '
                Write-Host "  $shown ms  |  $relayNote  |  Cloudflare sees $($warm.Loc)$speed"
                if ($st.Ms.Count) {
                    $m = [int](Get-Median $st.Ms)
                    if (!$script:TestBest -or $m -lt $script:TestBest) { $script:TestBest = $m; $script:TestBestServer = $row.Exit.Server }
                }
            }
        }
        # Cancelled during the last visit. Otherwise the last exit would be kept if it won.
        Test-Cancel
        $results = @(foreach ($st in $stats.Values) {
            $median = if ($st.Ms.Count) { [math]::Round((Get-Median $st.Ms),1) } else { $null }
            $jitter = if ($st.Jitter.Count) { [math]::Round(($st.Jitter | Measure-Object -Average).Average,1) } else { $null }
            $loss = if ($st.Attempts) { [math]::Round(100.0*$st.Fails/$st.Attempts,0) } else { 100 }
            $relaysUsed = (@($st.Relays | Group-Object | Sort-Object Count -Descending | ForEach-Object { if ($_.Count -gt 1) { "$($_.Name) x$($_.Count)" } else { $_.Name } }) -join ', ')
            [pscustomobject]@{Exit=$st.Exit; Median=$median; Jitter=$jitter; Loss=$loss; Speed=$st.Speed; Relays=$relaysUsed; Count=$st.Ms.Count}
        })
        $usable = @($results | Where-Object { $null -ne $_.Median -and $_.Loss -le 10 })
        if (!$usable.Count) { $usable = @($results | Where-Object { $null -ne $_.Median }) }
        if (!$usable.Count) { throw 'No exit could be measured.' }
        # Lowest median wins. Results within 2 ms are ties: among ties prefer the faster download, then lower jitter.
        $bestMedian = ($usable | Measure-Object Median -Minimum).Minimum
        $ties = @($usable | Where-Object { $_.Median -le $bestMedian + 2 })
        if ($CompareSpeed -and @($usable | Where-Object { $null -ne $_.Speed }).Count) { $ties = $usable }    # Speed was asked for, so speed decides.
        $win = $ties | Sort-Object @{Expression={ if ($null -ne $_.Speed) { -$_.Speed } else { 0 } }},Median,Jitter | Select-Object -First 1
        Write-Host "`nMeasured through Obscura  ($Rounds rounds x $PerVisit samples per exit)" -ForegroundColor Cyan
        $index = 0
        $results | Sort-Object @{Expression={ if ($null -ne $_.Median) { $_.Median } else { 1e9 } }},Jitter | ForEach-Object {
            $index++
            [pscustomobject]@{Rank=$index; Median=$(if ($null -ne $_.Median) { "$($_.Median) ms" } else { '-' })
                Jitter=$(if ($null -ne $_.Jitter) { "$($_.Jitter) ms" } else { '-' }); Failed="$($_.Loss)%"
                Download=$(if ($null -ne $_.Speed) { "$($_.Speed) Mbps" } else { '-' }); Server=$_.Exit.Server; City=$_.Exit.City
                Relays=$_.Relays; Pick=$(if ($_ -eq $win) { '<<' } else { '' })}
        } | Format-Table -AutoSize | Out-Host
        Write-Host $(if ($CompareSpeed) { 'The fastest download wins.' } else { 'Lowest median wins. Exits within 2 ms of the best count as ties, and the faster download wins a tie.' })
        $now = Get-ObscuraState
        if ($now.State -ne 'connected' -or $now.Exit.id -ne $win.Exit.ID) {
            Write-Host "Connecting to the winner: $($win.Exit.Server)..."
            Write-Status 'connecting' @{server=$win.Exit.Server; city=$win.Exit.City; ms=[int]$win.Median}
            $now = Connect-ObscuraExit $win.Exit.ID $win.Exit.Code
        }
        $completed = $true
        $killError = Complete-Connection $win.Exit.ID
        $dnsError = Use-ProfileDns
        Write-Host "Connected and verified  |  $(Format-ObscuraState $now)" -ForegroundColor Green
        Write-Status 'connected' @{killError=$killError; exit=$win.Exit.ID; server=$win.Exit.Server; city=$win.Exit.City; country=$win.Exit.Code; ms=[int]$win.Median; measured=$true; dnsError=$dnsError}
    } catch { $problem = $_ }
    finally {
        # Also reached with Ctrl+C.
        if (!$completed) {
            Write-Warning 'Test stopped before finishing. Restoring your previous Obscura connection...'
            Undo-Connection $saved
        }
    }
    if (!$problem) { return }
    $left = if (!$completed) { Get-UndoProblem $saved }
    if ($left) { throw "$($problem.Exception.Message) $left" }
    throw $problem
}

function Invoke-ConnectExit($Row) {
    # Windows PowerShell serializes an empty subexpression as {}. Direct
    # connections have no ranking estimate, so emit an explicit JSON null.
    $estimate = $null
    if ($null -ne $Row.Total) { $estimate = [int]$Row.Total }
    Write-Host "Connecting to $($Row.Exit.Server) ($($Row.Exit.City))..."
    Write-Status 'connecting' @{server=$Row.Exit.Server; city=$Row.Exit.City; ms=$estimate}
    $start = Get-Date
    $script:RulesBefore = $null
    $saved = Save-ObscuraTunnel
    try { $state = Connect-ObscuraExit $Row.Exit.ID $Row.Exit.Code }
    catch {
        $problem = $_
        if ($problem.Exception -is [OperationCanceledException]) {
            Write-Host 'Cancelled. Going back to how it was...'
            Undo-Connection $saved
            $left = Get-UndoProblem $saved
            if ($left) { throw "Cancelled. $left" }
            throw [OperationCanceledException]::new('Cancelled.')
        }
        # Without an earlier connection there is nothing to go back to. Obscura may still get through by itself.
        if (!$saved.ExitId) { throw $problem }
        $now = try { Get-ObscuraState } catch {}
        $kept = $now.State -eq 'connected' -and $now.Exit.id -eq $saved.ExitId
        # It failed before anything was changed.
        if ($kept -and !$script:RulesBefore) { throw $problem }
        Write-Warning "$($problem.Exception.Message) Going back to your earlier connection..."
        # A refused route may still be closing.
        if ($now.State -eq 'connected' -and !$kept) { try { Wait-ObscuraDisconnected } catch {} }
        Undo-Connection $saved
        $left = Get-UndoProblem $saved
        throw "$($problem.Exception.Message) $(if ($left) { $left } else { 'Your earlier connection is back.' })"
    }
    Write-Host "Connected and verified  |  $(Format-ObscuraState $state)" -ForegroundColor Green
    $killError = Complete-Connection $Row.Exit.ID
    $dnsError = Use-ProfileDns
    Write-Status 'connected' @{killError=$killError; exit=$Row.Exit.ID; server=$Row.Exit.Server; city=$Row.Exit.City; country=$Row.Exit.Code; ms=$estimate; dnsError=$dnsError}
    $race = Get-LastRelayRace $start.AddSeconds(-1)
    if ($race) { Write-Host "Obscura's entry server race: $(Format-RelayRace $race)" }
}

# ============================================================================================
# Custom DNS
# Obscura's service forces every lookup to its DNS with a Windows NRPT rule and rewrites it on each
# (re)connect. Custom DNS replaces the rule's servers, and a SYSTEM task re-applies them after reconnects.
# Encrypted DNS goes through dnsproxy, which can use QUIC and HTTP/3. The task runs it and lets it out through the VPN only.
# Windows' own DNS over HTTPS takes over whenever dnsproxy cannot do its work, with fallback to plain DNS turned off.
# ============================================================================================
$DnsRelayFile = Join-Path $env:ProgramData 'Hopscura\DnsRelay.cs'   # Installed with the helper, where only administrators can change it
$DnsProxyCode = Join-Path $env:ProgramData 'Hopscura\DnsProxy.cs'
$DnsProxyProgram = Join-Path $env:ProgramData 'Hopscura\dnsproxy-0.87.1.exe'   # setup.ps1 installs this version and checks it
$DnsRelayAddress = '127.0.0.54'
$TunnelDns = '10.64.0.1'                      # Mullvad's own DNS inside the tunnel, without filters

# The ids are shared with the app (gui/Dns.cs) and the Stream Deck settings page. tests/dns.ps1 compares them.
# Control D serves every free filter from the same two addresses. Its per-filter addresses do not all answer over HTTPS.
function Get-DnsCatalog {
    $list = [ordered]@{}
    $rows = @(
        @('cloudflare','Cloudflare, unfiltered','1.1.1.1 1.0.0.1','cloudflare-dns.com'),
        @('cloudflare-security','Cloudflare, blocks malware','1.1.1.2 1.0.0.2','security.cloudflare-dns.com'),
        @('cloudflare-family','Cloudflare, family filter','1.1.1.3 1.0.0.3','family.cloudflare-dns.com'),
        @('controld-p0','unfiltered'), @('controld-p1','blocks malware'), @('controld-p2','blocks ads and trackers'), @('controld-family','family filter'),
        @('nextdns-free','NextDNS Free, unfiltered','45.90.28.0 45.90.30.0','dns.nextdns.io'),
        @('dnssb','DNS.SB, unfiltered','185.222.222.222 45.11.45.11','dot.sb','https://doh.dns.sb/dns-query'),
        @('adguard-unfiltered','AdGuard DNS, unfiltered','94.140.14.140 94.140.14.141','unfiltered.adguard-dns.com'),
        @('adguard','AdGuard DNS, blocks ads and trackers','94.140.14.14 94.140.15.15','dns.adguard-dns.com'),
        @('adguard-family','AdGuard DNS, family filter','94.140.14.15 94.140.15.16','family.adguard-dns.com'),
        @('quad9','Quad9, blocks malware','9.9.9.9 149.112.112.112','dns.quad9.net'),
        # Offered by 1.1.0. No longer listed, but profiles, schedules and keys that use them keep working.
        @('controld-p3','blocks ads and social media','old'), @('controld-oisd-basic','OISD Basic','old'), @('controld-oisd','OISD Full','old'),
        @('controld-hagezi-light','Hagezi Light','old'), @('controld-hagezi-normal','Hagezi Normal','old'), @('controld-hagezi-pro','Hagezi Pro','old'),
        @('controld-hagezi-proplus','Hagezi Pro Plus','old'), @('controld-hagezi-ultimate','Hagezi Ultimate','old'), @('controld-hagezi-tif','Hagezi Threat Intelligence','old'),
        @('dns4eu','DNS4EU, blocks malware','86.54.11.1 86.54.11.201','protective.joindns4.eu','old'),
        @('dns4eu-noads','DNS4EU, blocks malware and ads','86.54.11.13 86.54.11.213','noads.joindns4.eu','old'),
        @('dns4eu-child','DNS4EU, child protection filter','86.54.11.12 86.54.11.212','child.joindns4.eu','old'),
        @('dns4eu-unfiltered','DNS4EU, unfiltered','86.54.11.100 86.54.11.200','unfiltered.joindns4.eu','old')
    )
    foreach ($m in $rows) {
        $old = $m[-1] -eq 'old'
        if ($m[0] -like 'controld-*') {
            $k = $m[0] -replace '^controld-(?=oisd|hagezi)','x-' -replace '^controld-',''
            $list[$m[0]] = @{name="Control D Free, $($m[1])"; servers=@('76.76.2.11','76.76.10.11'); template="https://freedns.controld.com/$k"; tls="$k.freedns.controld.com"; old=$old}
        } else {
            $list[$m[0]] = @{name=$m[1]; servers=@($m[2].Split(' ')); tls=$m[3]; old=$old
                template=$(if ($m.Count -gt 4 -and !$old) { $m[4] } else { "https://$($m[3])/dns-query" })}
        }
    }
    return $list
}
function Get-ListedDns { $all = Get-DnsCatalog; @($all.Keys | Where-Object { !$all[$_].old }) }

# Oblivious DNS: a relay passes on a sealed lookup, so the resolver never learns who asked. Different people run the two.
function Get-ObliviousDns {
    @{relays=@('https://odoh-relay.numa.rs/relay|178.104.229.30','https://odoh-relay.sh2o.link/proxy|161.22.44.208')
        targets=@(@{k='Amsterdam'; a=@('198.140.141.46'); o='https://ams01.dnscry.pt/dns-query'}, @{k='Frankfurt'; a=@('45.82.120.61'); o='https://fra01.dnscry.pt/dns-query'},
            @{k='Dusseldorf'; a=@('5.175.180.171'); o='https://dus01.dnscry.pt/dns-query'})}
}

# The providers to spread over: from the request, else the ones saved for this Windows user, else a few independent ones.
function Get-SpreadIds($Spec) {
    $listed = Get-ListedDns
    $text = [string]$Spec.providers
    if (!$text) {
        # A saved list can name a provider that is no longer offered.
        $text = @(([string](Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue).DnsSpread).Split(',') | Where-Object { $_ -in $listed }) -join ','
        if ($text -notlike '*,*') { $text = 'dnssb,cloudflare,controld-p0,adguard-unfiltered' }
    }
    $ids = @($text.Split(',') | Select-Object -Unique)
    if ($ids.Count -lt 2 -or $ids.Count -gt 8) { throw 'Choose 2 to 8 DNS providers to spread lookups over.' }
    foreach ($id in $ids) { if ($id -notin $listed) { throw 'Unknown DNS provider.' } }
    return $ids
}

# The user's own endpoint at NextDNS or Control D, remembered per Windows user in the registry, never in this file.
function Get-SavedDnsId([string]$Provider) {
    if ($Provider -eq 'nextdns') { return Get-SavedNextDns }
    $item = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    if ($item.ControlDResolver -match '\A[a-z0-9]{4,32}\z') { [pscustomobject]@{Profile=[string]$item.ControlDResolver; Device=[string]$item.ControlDDevice} }
}

function Get-ApprovedDns {
    $raw = (Get-ItemProperty -LiteralPath $StateKey -Name DnsCustom -ErrorAction SilentlyContinue).DnsCustom
    if ($raw) { try { $raw | ConvertFrom-Json } catch {} }
}

function Test-CustomDns($Servers,[string]$Template) {
    $list = @($Servers | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    if (!$list.Count -or $list.Count -gt 4) { throw 'Enter one to four DNS server IP addresses.' }
    $clean = @(foreach ($s in $list) {
        $ip = $null
        if ($s -notmatch '\A([0-9]{1,3}(\.[0-9]{1,3}){3}|[0-9A-Fa-f:.]*:[0-9A-Fa-f:.]*)\z' -or ![Net.IPAddress]::TryParse($s,[ref]$ip)) { throw "Not a valid IP address: $s" }
        $ip.ToString()
    })
    if ($Template -and $Template -notmatch '\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]*\z') {
        throw 'The DNS over HTTPS address must start with https:// and include a path, e.g. https://host/dns-query'
    }
    [pscustomobject]@{servers=$clean; template=$Template}
}

# Turns a choice {provider,id,device} into the servers and template to use. Everything is checked here, because the
# request comes from a program without Administrator rights. Custom servers are only ever read from the copy an
# administrator approved, so a request can name them but not change them.
function Resolve-DnsChoice($Spec) {
    $provider = [string]$Spec.provider
    $id = ([string]$Spec.id).Trim().ToLowerInvariant()
    $device = ([string]$Spec.device -replace '[^A-Za-z0-9 \-]','').Trim()
    if ($device.Length -gt 40) { $device = $device.Substring(0,40).Trim() }
    $choice = @{provider=$provider; id=''; device=''; servers=@(); template=''; tls=''; name=''; relay=''; over=@()}
    switch ($provider) {
        'obscura' { $choice.name = 'Obscura DNS' }
        { $_ -in 'nextdns','controld' } {
            if (!$id) {
                $saved = Get-SavedDnsId $provider
                if (!$saved) { throw "Add your $(if ($provider -eq 'nextdns') { 'NextDNS profile' } else { 'Control D resolver' }) ID under Protection > DNS first." }
                $id = $saved.Profile
                if (!$Spec.device) { $device = $saved.Device }
            }
            $choice.id = $id
            if ($provider -eq 'nextdns') {
                if ($id -notmatch '\A[0-9a-z]{6}\z') { throw 'A NextDNS profile ID has 6 characters, from my.nextdns.io > Setup.' }
                $choice.device = $device -replace ' ','--'
                $choice.name = 'NextDNS'; $choice.servers = @('45.90.28.0','45.90.30.0'); $choice.tls = "$id.dns.nextdns.io"
                $choice.template = "https://dns.nextdns.io/$id"
            } else {
                if ($id -notmatch '\A[a-z0-9]{4,32}\z') { throw 'A Control D resolver ID has only letters and digits, from the endpoint in your Control D dashboard.' }
                $choice.device = $device -replace ' ','-'
                $choice.name = 'Control D'; $choice.servers = @('76.76.2.22','76.76.10.22'); $choice.tls = "$id.dns.controld.com"
                $choice.template = "https://dns.controld.com/$id"
            }
            if ($choice.device) { $choice.template += "/$($choice.device)" }
        }
        'custom' {
            $saved = Get-ApprovedDns
            if (!$saved) { throw 'Set up your custom DNS servers under Protection > DNS first.' }
            $checked = Test-CustomDns $saved.servers ([string]$saved.template)
            $choice.name = 'Custom DNS'; $choice.servers = @($checked.servers); $choice.template = $checked.template
            if ($checked.template) { $choice.tls = ([uri]($checked.template -replace '\{.*$','')).Host }
        }
        'spread' {
            $choice.over = @(Get-SpreadIds $Spec); $choice.relay = 'spread'
            $choice.name = "Spread over $($choice.over.Count) providers"; $choice.servers = @($DnsRelayAddress)
        }
        'oblivious' { $choice.relay = 'oblivious'; $choice.name = 'Oblivious DNS'; $choice.servers = @($DnsRelayAddress) }
        'network' {
            $physical = Get-PhysicalAdapter
            $lan = if ($physical) { @((Get-DnsClientServerAddress -InterfaceIndex $physical.Index -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses | Where-Object { $_ }) } else { @() }
            if (!$lan.Count) { throw 'No DNS server found on your network adapter.' }
            $choice.name = 'Your network''s DNS'; $choice.servers = $lan
        }
        default {
            $preset = if ($provider) { (Get-DnsCatalog)[$provider] }
            if (!$preset) { throw 'Unknown DNS provider.' }
            $choice.name = $preset.name; $choice.servers = @($preset.servers); $choice.template = $preset.template; $choice.tls = $preset.tls
        }
    }
    return $choice
}

function Get-DnsTaskConfig {
    $task = Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
    if ($task -and $task.Description) { try { return ($task.Description | ConvertFrom-Json) } catch {} }
}

function Get-NrptServers {
    if (Test-Path -LiteralPath $NrptKey) { return [string](Get-ItemProperty -LiteralPath $NrptKey).GenericDNSServers }
}

function Get-ObscuraAdapterDns {
    $adapter = Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceDescription -like 'Obscura*' -or $_.Name -like 'Obscura*' } | Select-Object -First 1
    if ($adapter) { @((Get-DnsClientServerAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses) }
}

# True while dnsproxy answers Windows' lookups.
function Test-DnsProxied($Config,[string]$Servers) { return [bool]($Config.proxy -and $Servers -eq $DnsRelayAddress) }

function Set-DnsState([string]$Name,$Value) {
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name $Name -Value ([string]$Value)
}

# True when Windows will use DNS over HTTPS for every one of these servers and never fall back to plain DNS.
function Test-DnsEncrypted([string]$Servers,[string]$Template) {
    if (!$Servers -or !$Template) { return $false }
    foreach ($ip in $Servers.Split(';')) {
        $doh = Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue
        if (!$doh -or $doh.DohTemplate -ne $Template -or !$doh.AutoUpgrade -or $doh.AllowFallbackToUdp) { return $false }
    }
    return $true
}

# What the app, the keys and the terminal show.
#   health  ok, checking, failing, paused, applying, stopped, waiting (Obscura is disconnected)
function Get-DnsInfo {
    $config = Get-DnsTaskConfig
    $now = Get-NrptServers
    $saved = Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue
    $time = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $until = 0L
    $null = [long]::TryParse([string]$saved.DnsPausedUntil,[ref]$until)
    $info = @{provider='obscura'; name='Obscura DNS'; id=''; device=''; encrypted=$false; servers=[string]$now; note=''; pausedUntil=0; health='ok'; relay=''; over=''; via=''}
    if ($null -eq $now) { $info.health = 'waiting' }
    if ($config -and !$config.temp) {
        $info.provider = if ($config.provider) { [string]$config.provider } elseif ($config.nextdns) { 'nextdns' } else { 'custom' }
        $info.name = if ($config.name) { [string]$config.name } elseif ($config.nextdns) { 'NextDNS' } else { [string]$config.label }
        $info.id = [string]$config.id; $info.device = [string]$config.device
        if ($config.nextdns) { $info.note = [string]$(if ($saved.DnsServers) { $saved.DnsServers } else { $saved.NextDnsServers }) }
        if ($config.relay) {
            $info.relay = [string]$config.relay
            $catalog = Get-DnsCatalog
            $info.over = @($config.over | Where-Object { $_ -and $catalog.Contains($_) } | ForEach-Object { $catalog[$_].name -replace ',.*$','' } | Select-Object -Unique) -join ', '
        }
        $checked = 0L
        $null = [long]::TryParse([string]$saved.DnsCheckedAt,[ref]$checked)
        $proxied = Test-DnsProxied $config $now
        $ours = $proxied -or ($now -and $now -notmatch '^(10\.64\.0\.1|100\.64\.0\.\d+)$' -and ($config.nextdns -or $now -eq (@($config.servers) -join ';')))
        $info.health = if ($null -eq $now) { 'waiting' }
            elseif ((Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue).State -ne 'Running') { 'stopped' }
            elseif (!$ours) { 'applying' }
            elseif ($saved.DnsHealth -and [math]::Abs($time-$checked) -lt 200000) { [string]$saved.DnsHealth } else { 'checking' }
        # Hopscura's DNS service has no unencrypted path.
        if ($config.proxy -and $ours) {
            # Windows also answers while dnsproxy starts. It is only named once dnsproxy did not work.
            $info.via = if ($proxied -or $saved.DnsVia -eq 'windows') { [string]$saved.DnsVia } else { '' }
            if ($proxied) { $info.servers = @($config.servers) -join ';' }
        }
        if ($ours) { $info.encrypted = if ($config.relay -or $proxied) { $info.health -ne 'stopped' } else { Test-DnsEncrypted $now ([string]$config.template) } }
    }
    if ($until -gt $time -and $config) { $info.pausedUntil = $until; $info.health = 'paused'; $info.encrypted = $false }
    return $info
}

function Format-DnsState {
    $i = Get-DnsInfo
    $text = $i.name + $(if ($i.id) { " $($i.id)" })
    if ($i.provider -eq 'obscura') {
        if ($i.health -eq 'waiting') { return 'Windows default (Obscura disconnected)' }
        if ($i.servers -match '^100\.64\.0\.') { $text = 'Obscura with content blocking' }
    } elseif ($i.encrypted) { $text += ', encrypted' + $(if ($i.via -eq 'quic') { ' over QUIC' } elseif ($i.via -eq 'tls') { ' over TLS' } elseif ($i.via -eq 'windows') { ' by Windows' }) }
    $state = switch ($i.health) {
        'ok' { 'active' } 'checking' { 'active' } 'waiting' { 'applies on connect' } 'applying' { 're-applying' }
        'paused' { "filter paused until $([DateTimeOffset]::FromUnixTimeMilliseconds($i.pausedUntil).LocalDateTime.ToString('HH:mm'))" }
        'failing' { 'NOT ANSWERING' } 'stopped' { 'background task stopped, set it again' }
    }
    return "$text  [$state]" + $(if ($i.note) { "  servers: $($i.note)" })
}

# Deleting the key needs write access to its parent, which can be refused. Empty it then, so removal can finish.
function Remove-MachineState {
    if (!(Test-Path -LiteralPath $StateKey)) { return }
    try { Remove-Item -LiteralPath $StateKey -Recurse -Force -ErrorAction Stop }
    catch { foreach ($name in @((Get-Item -LiteralPath $StateKey).Property)) { Remove-ItemProperty -LiteralPath $StateKey -Name $name -Force -ErrorAction Stop } }
}

# -KeepRule: another provider follows. Until then Mullvad's DNS inside the VPN answers.
function Remove-CustomDns([switch]$KeepRule) {
    $config = Get-DnsTaskConfig
    $task = Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
    if ($task) { Stop-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue }
    # Away from the old servers before their encryption goes. Otherwise Windows would ask them in plain text for a moment.
    if (Test-Path -LiteralPath $NrptKey) {
        $default = @(if (!$KeepRule) { Get-ObscuraAdapterDns })
        if (!$default.Count) { $default = @($TunnelDns) }
        Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value ($default -join ';')
        Clear-DnsClientCache
    }
    if ($config -and $config.doh) {
        foreach ($d in @($config.doh)) {
            if ($d.prev) {
                Set-DnsClientDohServerAddress -ServerAddress $d.ip -DohTemplate $d.prev.template -AutoUpgrade ([bool]$d.prev.auto) -AllowFallbackToUdp ([bool]$d.prev.fallback) -ErrorAction SilentlyContinue | Out-Null
            } else { Remove-DnsClientDohServerAddress -ServerAddress $d.ip -ErrorAction SilentlyContinue }
        }
    }
    if ($config -and $config.nextdns) {
        # NextDNS entries (anycast and nearest servers) all use the profile's template, which Windows never ships.
        Get-DnsClientDohServerAddress -ErrorAction SilentlyContinue | Where-Object { $_.DohTemplate -eq $config.template } |
            ForEach-Object { Remove-DnsClientDohServerAddress -ServerAddress $_.ServerAddress -ErrorAction SilentlyContinue }
    }
    # The task last: it holds what has to be undone, so after a failure this can run again.
    if ($task) { Unregister-ScheduledTask -TaskName $DnsTaskName -Confirm:$false }
    if (Test-Path -LiteralPath $StateKey) {
        Remove-ItemProperty -LiteralPath $StateKey -Name NextDnsServers,NextDnsUpdated,DnsServers,DnsHealth,DnsCheckedAt,DnsPausedUntil,DnsError,DnsVia -ErrorAction SilentlyContinue
    }
}

# Obscura's own DNS, with a second try. Says what went wrong when neither worked.
function Reset-Dns {
    foreach ($try in 1,2) { try { Remove-CustomDns; return '' } catch { $why = $_.Exception.Message } }
    return $why
}

function Register-DnsKeeper([string]$Script,$Description) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($Script))
    $action = New-ScheduledTaskAction -Execute "$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\powershell.exe" -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew
    $text = ConvertTo-Json -Compress -Depth 5 $Description
    Register-ScheduledTask -TaskName $DnsTaskName -Description $text -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName $DnsTaskName
}

# The SYSTEM task's script. Its settings travel as encoded data, never as code.
# It only changes Obscura's own rule, and only while that rule exists (Obscura connected).
# NextDNS's anycast addresses can route far away (e.g. Madrid from Amsterdam), so after every (re)connect it does what
# ping.nextdns.io does: fetches the servers near the VPN exit, times a TCP connection to each and uses the two fastest,
# preferring two hosting companies. Anycast is the fallback.
# Lookups are checked every minute. A provider that stops answering is reported, never replaced with plain DNS.
# With dnsproxy: each way to reach the provider is tried in turn, best first, and Windows' own DNS over HTTPS is the last one.
# Windows answers while dnsproxy starts and at once when it stops. While Windows answers, dnsproxy gets a new chance every minute.
function New-DnsKeeperScript($Config) {
    $data = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Config -Compress -Depth 6)))
    return @'
$c = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('__DATA__')) | ConvertFrom-Json
$k = $c.nrpt; $state = $c.state; $base = @($c.servers)
$curl = Join-Path $env:SystemRoot 'System32\curl.exe'
$current = ''; $fails = 0; $lastCheck = Get-Date
function Now { [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() }
function Save($n,$v) {
    if (!(Test-Path -LiteralPath $state)) { $null = New-Item -Path $state -Force }
    Set-ItemProperty -LiteralPath $state -Name $n -Value ([string]$v)
}
function Point($servers) { Set-ItemProperty -LiteralPath $k -Name GenericDNSServers -Value $servers; Clear-DnsClientCache }
function Measure-Edge($ip) {
    $t = @(foreach ($i in 1..3) {
        $o = & $curl -q -s -o NUL -m 4 -w '%{time_connect}' --resolve "dns.nextdns.io:443:$ip" 'https://dns.nextdns.io/' 2>$null
        if ($LASTEXITCODE -eq 0 -and $o) { [double]::Parse($o,[Globalization.CultureInfo]::InvariantCulture)*1000 }
    })
    if ($t.Count -ge 2) { return (@($t | Sort-Object))[1] }
}
function Select-Edges {
    try { $list = @((& $curl -q -s -m 8 'https://dns.nextdns.io/servers') -join '' | ConvertFrom-Json) } catch { return }
    $res = @(foreach ($s in ($list | Select-Object -First 10)) {
        $ip = @($s.ips | Where-Object { $_ -match '^\d+(\.\d+){3}$' })[0]
        if (!$ip) { continue }
        $ms = Measure-Edge $ip
        if ($null -ne $ms) {
            $name = ([string]$s.hostname) -replace '-\d+\.edge\.nextdns\.io$',''
            [pscustomobject]@{IP=$ip; Ms=[math]::Round($ms); Name=$name; Company=$name.Split('-')[0]}
        }
    })
    $sorted = @($res | Sort-Object Ms)
    if (!$sorted.Count) { return }
    $second = $sorted | Where-Object { $_.Company -ne $sorted[0].Company } | Select-Object -First 1
    if (!$second) { $second = $sorted | Select-Object -Skip 1 -First 1 }
    @($sorted[0],$second) | Where-Object { $_ }
}
function Set-Doh($ip) {
    $a = @{ServerAddress=$ip; DohTemplate=$c.template; AllowFallbackToUdp=$false; AutoUpgrade=$true}
    if (Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue) { $null = Set-DnsClientDohServerAddress @a } else { $null = Add-DnsClientDohServerAddress @a }
}
function Test-Lookup {
    # A name that does not exist still proves the server answered.
    try { $null = Resolve-DnsName "$([guid]::NewGuid().ToString('N')).$($c.probe)" -Type A -DnsOnly -QuickTimeout -ErrorAction Stop; return $true }
    catch { return ($_.Exception.NativeErrorCode -in 9003,9501) }
}
$ways = @(); $way = -1; $retry = [datetime]::MaxValue
if ($c.proxy) { try { Add-Type -Path $c.proxy.code -ReferencedAssemblies System,System.Core; $ways = @($c.proxy.ways) } catch { Save DnsVia windows } }
# Slow counts as no answer: then QUIC failed and only its own fallback answered.
function Test-Proxy { [Hopscura.DnsProxy]::Answers("$([guid]::NewGuid().ToString('N')).$($c.probe)",$c.proxy.at,53,1900) }
# Starts at way number $from and returns the number of the first that works. -1: none, so Windows keeps answering.
function Use-Proxy($servers,[int]$from) {
    for ($i = $from; $i -lt $ways.Count; $i++) {
        $w = $ways[$i]
        try {
            [Hopscura.DnsProxy]::Start($c.proxy.exe,$c.proxy.at,53,[string[]]@($servers),$w.via,[string]$w.name,$w.host,$w.path)
            foreach ($n in 1..2) { if (Test-Proxy) { Save DnsVia $w.via; return $i } }
        } catch {}
    }
    try { [Hopscura.DnsProxy]::Stop() } catch {}
    Save DnsVia windows
    return -1
}
if ($c.relay) {
    try {
        Add-Type -Path $c.relay.file -ReferencedAssemblies System,System.Core
        $up = @(foreach ($x in $c.relay.up) {
            $u = New-Object Hopscura.DnsUpstream
            $u.Key = [string]$x.k; $u.Addresses = [string[]]@($x.a); $u.Tls = [string]$x.t; $u.Target = [string]$x.o
            $u
        })
        [Hopscura.DnsRelay]::Start($base[0],53,$up,[string[]]@($c.relay.relays),($c.relay.mode -eq 'spread'),[Convert]::FromBase64String($c.relay.key))
    } catch { Save DnsError $_.Exception.Message; exit 1 }
}
while ($true) {
    try {
        $until = 0L
        $null = [long]::TryParse([string](Get-ItemProperty -LiteralPath $state -Name DnsPausedUntil -ErrorAction SilentlyContinue).DnsPausedUntil,[ref]$until)
        $left = $until-(Now)
        $paused = $left -gt 0 -and $left -le 3660000
        if ($c.temp -and !$paused) {
            if (Test-Path -LiteralPath $k) {
                $nic = Get-NetAdapter | Where-Object { $_.InterfaceDescription -like 'Obscura*' -or $_.Name -like 'Obscura*' } | Select-Object -First 1
                $own = @((Get-DnsClientServerAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4).ServerAddresses)
                if ($own.Count) { Point ($own -join ';') }
            }
            Unregister-ScheduledTask -TaskName $c.task -Confirm:$false
            return
        }
        $v = (Get-ItemProperty -LiteralPath $k -Name GenericDNSServers -ErrorAction Stop).GenericDNSServers
        if ($paused) {
            if ($v -ne $c.plain) { Point $c.plain }
            $current = ''
        } elseif ($v -ne $current) {
            $ips = $base; $note = ''
            if ($c.nextdns) {
                Start-Sleep -Seconds 1
                $edges = @(Select-Edges)
                if ($edges.Count) { $ips = @($edges.IP); $note = ($edges | ForEach-Object { "$($_.Name) $($_.Ms) ms" }) -join ', ' } else { $note = 'anycast fallback' }
                foreach ($ip in $ips) { Set-Doh $ip }
                Get-DnsClientDohServerAddress | Where-Object { $_.DohTemplate -eq $c.template -and $_.ServerAddress -notin ($ips + $base) } |
                    ForEach-Object { Remove-DnsClientDohServerAddress -ServerAddress $_.ServerAddress -ErrorAction SilentlyContinue }
            }
            $current = $ips -join ';'
            if ($v -ne $current) { Point $current }
            Save DnsServers $note
            if ($ways.Count) {
                $retry = (Get-Date).AddSeconds(60)
                $way = Use-Proxy $ips 0
                if ($way -ge 0) { $current = $c.proxy.at; Point $current }
            }
            $fails = 0
            $lastCheck = (Get-Date).AddSeconds(-57)
        } elseif ($way -ge 0 -and ![Hopscura.DnsProxy]::Running) {
            # Started again right away, unless it only just started.
            $again = (Get-Date) -ge $retry; $way = -1; $retry = (Get-Date).AddSeconds(60); $current = $ips -join ';'
            Point $current
            if ($again) {
                $way = Use-Proxy $ips 0
                if ($way -ge 0) { $current = $c.proxy.at; Point $current }
            } else { Save DnsVia windows }
        } elseif ($ways.Count -and $way -lt 0 -and (Get-Date) -ge $retry) {
            $retry = (Get-Date).AddSeconds(60)
            $way = Use-Proxy $ips 0
            if ($way -ge 0) { $current = $c.proxy.at; Point $current; $fails = 0; $lastCheck = (Get-Date).AddSeconds(-57) }
        } elseif (((Get-Date) - $lastCheck).TotalSeconds -ge 60) {
            $lastCheck = Get-Date
            if ($(if ($way -ge 0) { Test-Proxy } else { Test-Lookup })) { $fails = 0; Save DnsHealth ok; Save DnsCheckedAt (Now) }
            else {
                $fails++
                if ($fails -ge 2 -and $way -ge 0) {
                    # Windows answers first, then the next way gets its chance.
                    $next = $way+1; $way = -1; $fails = 0; $retry = (Get-Date).AddSeconds(60); $current = $ips -join ';'
                    Point $current
                    $way = Use-Proxy $ips $next
                    if ($way -ge 0) { $current = $c.proxy.at; Point $current }
                } elseif ($fails -ge 2 -and $c.nextdns -and $current -ne ($base -join ';')) {
                    $ips = $base; $current = $base -join ';'; $fails = 0
                    Point $current
                    Save DnsServers 'anycast fallback (nearest servers stopped answering)'
                } elseif ($fails -ge 2) { Save DnsHealth failing; Save DnsCheckedAt (Now) }
                if ($fails) { $lastCheck = (Get-Date).AddSeconds(-45) }
            }
        }
    } catch {}
    Start-Sleep -Seconds 2
}
'@.Replace('__DATA__',$data)
}

# What the task needs to run Hopscura's own DNS service, or nothing when Windows can use the provider itself.
function New-DnsRelayConfig($Choice) {
    if (!$Choice.relay) { return $null }
    $relays = @(); $key = ''
    if ($Choice.relay -eq 'oblivious') { $data = Get-ObliviousDns; $relays = $data.relays; $up = $data.targets }
    else {
        $catalog = Get-DnsCatalog
        $up = @(foreach ($id in $Choice.over) { @{k=$id; a=$catalog[$id].servers; t=$catalog[$id].tls} })
    }
    if ($Choice.relay -eq 'spread') {
        # Decides which provider gets which site. Kept, so that a site stays with its provider.
        $key = [string](Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue).DnsSpreadKey
        if ($key -notmatch '\A[A-Za-z0-9+/]{43}=\z') {
            $bytes = New-Object byte[] 32
            $random = [Security.Cryptography.RandomNumberGenerator]::Create(); $random.GetBytes($bytes); $random.Dispose()
            $key = [Convert]::ToBase64String($bytes); Set-DnsState DnsSpreadKey $key
        }
    }
    return @{file=$DnsRelayFile; mode=$Choice.relay; key=$key; relays=@($relays); up=@($up)}
}

# The ways dnsproxy can reach a provider, best first. None when only Windows can do it, for example at an unusual port.
function Get-DnsProxyWays($Choice) {
    if ($Choice.relay -or !$Choice.template -or $Choice.template -notmatch '\Ahttps://([A-Za-z0-9.-]+)(/[A-Za-z0-9._~/%-]*)(\{\?dns\})?\z') { return }
    $server = $Matches[1]; $path = $Matches[2]
    if (Test-LocalServers $Choice.servers) { return }                 # Outside the VPN, where dnsproxy may not go
    $quic = if ($Choice.provider -in 'nextdns','controld') { if (!$Choice.device) { $Choice.tls } }   # A device name is only sent over HTTPS
        elseif ($Choice.provider -match '\A(controld-|adguard|quad9|nextdns-free)') { $Choice.tls }
    if ($quic) { @{via='quic'; name=$quic; host=$server; path=$path} }
    @{via='https'; name=''; host=$server; path=$path}
    # A custom address says nothing about DNS over TLS.
    if ($Choice.tls -and !$Choice.device -and $Choice.provider -ne 'custom') { @{via='tls'; name=$Choice.tls; host=''; path=''} }
}

function New-DnsProxyConfig($Choice) {
    $ways = @(Get-DnsProxyWays $Choice)
    if ($ways.Count -and (Test-Path -LiteralPath $DnsProxyCode) -and (Test-Path -LiteralPath $DnsRelayFile) -and (Test-Path -LiteralPath $DnsProxyProgram)) {
        return @{code=@($DnsProxyCode,$DnsRelayFile); exe=$DnsProxyProgram; at=$DnsRelayAddress; ways=$ways}
    }
}

function New-DnsKeeperConfig($Choice) {
    @{proxy=(New-DnsProxyConfig $Choice); nrpt=$NrptKey; state=$StateKey; task=$DnsTaskName; plain=$TunnelDns; servers=@($Choice.servers); template=[string]$Choice.template
        nextdns=($Choice.provider -eq 'nextdns'); temp=($Choice.provider -eq 'temp'); relay=(New-DnsRelayConfig $Choice); probe=$(if ($Choice.provider -eq 'nextdns') { 'test.nextdns.io' } else { 'example.com' })}
}

# -NoWait: do not wait for NextDNS's nearest servers. Anycast is used until they are chosen.
function Set-Dns($Choice,[switch]$NoWait) {
    if ($Choice.provider -eq 'obscura') {
        $problem = Reset-Dns
        if ($problem) { throw "Obscura's own DNS could not be put back. Try again. $problem" }
        Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green
        return
    }
    if ($Choice.template -and !(Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue)) {
        throw 'Encrypted DNS needs Windows 11 or Windows Server 2022. This version of Windows cannot do DNS over HTTPS.'
    }
    if ($Choice.relay -and !(Test-Path -LiteralPath $DnsRelayFile)) { throw 'This needs the background helper. Open the Hopscura app and choose Set up helper first.' }
    Assert-DnsAllowed $Choice.provider $Choice.servers
    $want = @($Choice.servers) -join ';'
    $description = @{ver=2; label=$Choice.name; name=$Choice.name; provider=$Choice.provider; id=$Choice.id; device=$Choice.device
        servers=@($Choice.servers); template=$Choice.template; nextdns=($Choice.provider -eq 'nextdns'); relay=[string]$Choice.relay; over=@($Choice.over); proxy=[bool](New-DnsProxyConfig $Choice); doh=@()}
    try {
        Remove-CustomDns -KeepRule
        if ($Choice.template) {
            foreach ($ip in $Choice.servers) {
                $old = Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue
                $prev = if ($old) { @{template=$old.DohTemplate; auto=[bool]$old.AutoUpgrade; fallback=[bool]$old.AllowFallbackToUdp} } else { $null }
                if ($old) { Set-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Choice.template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
                else { Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Choice.template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
                $description.doh += @{ip=$ip; prev=$prev}
            }
        }
        # Hopscura's own DNS service takes a moment to start. The task switches to it then. Until that, Mullvad's DNS inside the VPN answers.
        if (Test-Path -LiteralPath $NrptKey) { Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value $(if ($Choice.relay) { $TunnelDns } else { $want }) }
        Clear-DnsClientCache
        Register-DnsKeeper (New-DnsKeeperScript (New-DnsKeeperConfig $Choice)) $description
        if ($Choice.relay -and !$NoWait -and (Test-Path -LiteralPath $NrptKey)) {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            while ((Get-NrptServers) -ne $want) {
                $problem = (Get-ItemProperty -LiteralPath $StateKey -ErrorAction SilentlyContinue).DnsError
                if ($problem) { throw "Hopscura's DNS service did not start. $problem" }
                if ($clock.Elapsed.TotalSeconds -gt 25) { throw "Hopscura's DNS service did not start." }
                Start-Sleep -Milliseconds 300
            }
            Clear-DnsClientCache
        }
    } catch {
        # Half-applied DNS would leave plain lookups going to an encrypted provider. Put Obscura's own back.
        $why = $_.Exception.Message
        $problem = Reset-Dns
        foreach ($d in $description.doh) {
            if ($d.prev) { Set-DnsClientDohServerAddress -ServerAddress $d.ip -DohTemplate $d.prev.template -AutoUpgrade $d.prev.auto -AllowFallbackToUdp $d.prev.fallback -ErrorAction SilentlyContinue | Out-Null }
            else { Remove-DnsClientDohServerAddress -ServerAddress $d.ip -ErrorAction SilentlyContinue }
        }
        if ($problem) { throw "Could not change DNS, or put Obscura's own back. Choose Obscura DNS to try again. $why" }
        throw "Could not change DNS, so Obscura's own is back in use. $why"
    }
    Write-Host "DNS set: $($Choice.name)" -ForegroundColor Green
    if ($Choice.provider -eq 'nextdns' -and !$NoWait -and (Test-Path -LiteralPath $NrptKey)) {
        Write-Host 'Finding the nearest NextDNS servers through the VPN...'
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do { Start-Sleep -Milliseconds 500; $picked = (Get-ItemProperty -LiteralPath $StateKey -Name DnsServers -ErrorAction SilentlyContinue).DnsServers }
        while (!$picked -and $clock.Elapsed.TotalSeconds -lt 30)
        if ($picked) { Write-Host "Using: $picked" } else { Write-Warning 'Still choosing servers. Check the DNS line in the menu in a moment.' }
    }
    Write-Host "A background task ('$DnsTaskName', runs as SYSTEM) re-applies it after Obscura reconnects."
}

function Test-SameDns($Choice) {
    $config = Get-DnsTaskConfig
    if ($Choice.provider -eq 'obscura') { return !$config }
    return [bool]($config -and $config.ver -ge 2 -and !$config.temp -and $config.provider -eq $Choice.provider -and
        [string]$config.relay -eq [string]$Choice.relay -and (@($config.over) -join ',') -eq (@($Choice.over) -join ',') -and
        [string]$config.template -eq $Choice.template -and (@($config.servers) -join ';') -eq (@($Choice.servers) -join ';'))
}

# A profile's DNS, applied once its connection is verified. Returns what went wrong, if anything.
function Use-ProfileDns {
    if (!$ProfileDns) { return '' }
    try {
        $choice = Resolve-DnsChoice $ProfileDns
        Assert-DnsAllowed $choice.provider $choice.servers
        if (!(Test-SameDns $choice)) { $null = Set-Dns $choice -NoWait }
        return ''
    } catch {
        Write-Warning "DNS: $($_.Exception.Message)"
        return [string]$_.Exception.Message
    }
}

# The task holds the DNS service or dnsproxy it started with. After an update, start it again with the new one.
function Restart-DnsRelay {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return }
    if (!$config.relay) {
        if (!$config.template) { return }
        $choice = Resolve-DnsChoice @{provider=[string]$config.provider; id=[string]$config.id; device=[string]$config.device}
        # Custom servers may have been approved but not chosen since.
        if (@(Get-DnsProxyWays $choice).Count -and (Test-SameDns $choice)) { Set-Dns $choice -NoWait }
        return
    }
    # Left-out providers fall back to the saved list, then to the usual ones.
    $listed = Get-ListedDns; $over = @($config.over | Where-Object { $_ -in $listed })
    Set-Dns (Resolve-DnsChoice @{provider=[string]$config.provider; providers=$(if ($over.Count -ge 2) { $over -join ',' })}) -NoWait
}

# Tasks registered by 1.0.0 do not report health and cannot pause. Register them again with the same servers.
function Update-DnsTask {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.ver -ge 2) { return }
    if ($config.nextdns) {
        if ($config.template -notmatch '\Ahttps://dns\.nextdns\.io/([0-9a-z]{6})(?:/([A-Za-z0-9\-]+))?\z') { return }
        Set-Dns (Resolve-DnsChoice @{provider='nextdns'; id=$Matches[1]; device=([string]$Matches[2] -replace '--',' ')}) -NoWait
        return
    }
    $template = if ($config.doh) { [string](Get-DnsClientDohServerAddress -ServerAddress @($config.servers)[0] -ErrorAction SilentlyContinue).DohTemplate } else { '' }
    Save-CustomDns @($config.servers) $template
    Set-Dns (Resolve-DnsChoice @{provider='custom'}) -NoWait
}

function Save-CustomDns($Servers,[string]$Template) {
    $checked = Test-CustomDns $Servers $Template
    Set-DnsState DnsCustom (ConvertTo-Json $checked -Compress)
}

# Pausing uses Mullvad's unfiltered DNS inside the tunnel, so lookups stay in the VPN. The task ends the pause.
function Suspend-DnsFilter([int]$Minutes = 5) {
    if ($Minutes -lt 1 -or $Minutes -gt 60) { throw 'Pause for 1 to 60 minutes.' }
    if (!(Test-Path -LiteralPath $NrptKey)) { throw 'Connect Obscura first.' }
    Update-DnsTask
    if (!(Get-DnsTaskConfig)) {
        if ((Get-NrptServers) -notmatch '^100\.64\.0\.') { throw 'There is no DNS filter to pause.' }
        $temp = @{provider='temp'; servers=@(); template=''}
        Set-DnsState DnsPausedUntil ([DateTimeOffset]::UtcNow.AddMinutes($Minutes).ToUnixTimeMilliseconds())
        Register-DnsKeeper (New-DnsKeeperScript (New-DnsKeeperConfig $temp)) @{ver=2; temp=$true; label='Filter paused'}
    }
    Set-DnsState DnsPausedUntil ([DateTimeOffset]::UtcNow.AddMinutes($Minutes).ToUnixTimeMilliseconds())
    Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value $TunnelDns
    Clear-DnsClientCache
    Write-Host "DNS filter paused for $Minutes min. Lookups use Mullvad DNS inside the VPN." -ForegroundColor Yellow
}

function Resume-DnsFilter {
    if (!(Get-DnsTaskConfig)) { return }
    Set-DnsState DnsPausedUntil 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-NrptServers) -eq $TunnelDns -and $clock.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 400 }
    if ((Get-NrptServers) -eq $TunnelDns) { throw 'The DNS filter did not come back. Lookups still use Mullvad DNS inside the VPN. Choose your DNS provider again.' }
    Write-Host 'DNS filter is back on.' -ForegroundColor Green
}

function Test-DnsWorks {
    foreach ($i in 1..5) {
        Clear-DnsClientCache
        try { $null = Resolve-DnsName 'example.com' -Type A -DnsOnly -QuickTimeout -ErrorAction Stop; return $true } catch { Start-Sleep -Milliseconds 700 }
    }
    return $false
}

# ---- Direct lookups, to measure a provider or to learn which servers it uses. They skip Windows' DNS settings.
function New-DnsQuery([string]$Name) {
    $bytes = [Collections.Generic.List[byte]]::new()
    $bytes.AddRange([byte[]]((Get-Random -Maximum 256),(Get-Random -Maximum 256),1,0,0,1,0,0,0,0,0,0))
    foreach ($label in $Name.Split('.')) { $bytes.Add([byte]$label.Length); $bytes.AddRange([Text.Encoding]::ASCII.GetBytes($label)) }
    $bytes.AddRange([byte[]](0,0,1,0,1))
    return ,$bytes.ToArray()
}

function Read-StreamBytes($Stream,[int]$Count) {
    $buffer = New-Object byte[] $Count
    $done = 0
    while ($done -lt $Count) {
        $read = $Stream.Read($buffer,$done,$Count-$done)
        if ($read -le 0) { throw 'The DNS server closed the connection.' }
        $done += $read
    }
    return ,$buffer
}

# Several lookups over one DNS over TLS connection. Returns the time of each in ms. The connection itself is not counted.
function Measure-TlsLookup([string]$Server,[string]$TlsName,[string[]]$Names,[string]$Source) {
    $local = [Net.IPEndPoint]::new($(if ($Source) { [Net.IPAddress]::Parse($Source) } else { [Net.IPAddress]::Any }),0)
    $client = [Net.Sockets.TcpClient]::new($local)
    try {
        $client.NoDelay = $true; $client.ReceiveTimeout = 3000; $client.SendTimeout = 3000
        $pending = $client.BeginConnect($Server,853,$null,$null)
        if (!$pending.AsyncWaitHandle.WaitOne(3000)) { throw 'The DNS server did not answer.' }
        $client.EndConnect($pending)
        $tls = [Net.Security.SslStream]::new($client.GetStream(),$false)
        # Some providers only accept TLS 1.3 (12288), which Windows has since version 11.
        $versions = if ([Environment]::OSVersion.Version.Build -ge 20348) { 3072 -bor 12288 } else { 3072 }
        $tls.AuthenticateAsClient($TlsName,$null,[Security.Authentication.SslProtocols]$versions,$false)
        foreach ($name in $Names) {
            $query = New-DnsQuery $name
            $frame = [byte[]](@([byte]($query.Length -shr 8),[byte]($query.Length -band 255)) + $query)
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $tls.Write($frame,0,$frame.Length); $tls.Flush()
            $size = Read-StreamBytes $tls 2
            $reply = Read-StreamBytes $tls ($size[0]*256 + $size[1])
            if ($reply[0] -ne $query[0] -or $reply[1] -ne $query[1]) { throw 'Unexpected DNS reply.' }
            $clock.Elapsed.TotalMilliseconds
        }
    } finally { $client.Dispose() }
}

function Measure-PlainLookup([string]$Server,[string[]]$Names,[string]$Source) {
    $client = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Parse($Source),0))
    try {
        $client.Client.ReceiveTimeout = 3000
        $client.Connect($Server,53)
        foreach ($name in $Names) {
            $query = New-DnsQuery $name
            $from = [Net.IPEndPoint]::new([Net.IPAddress]::Any,0)
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $null = $client.Send($query,$query.Length)
            do { $reply = $client.Receive([ref]$from) } while ($reply[0] -ne $query[0] -or $reply[1] -ne $query[1])
            $clock.Elapsed.TotalMilliseconds
        }
    } finally { $client.Dispose() }
}

# Providers share servers between their filters, so one row each is enough.
function Invoke-DnsSpeedTest {
    $source = Get-TunnelSource
    $state = Get-ObscuraState
    $config = Get-DnsTaskConfig
    $next = '45.90.28.0'
    # Not Hopscura's own listener, which answers for dnsproxy and takes no DNS over TLS.
    if ($config.nextdns) { $live = [string](Get-NrptServers); if ($live -match '^\d+(\.\d+){3}(;|$)' -and $live -notmatch '^1(0|00)\.64\.' -and $live -ne $DnsRelayAddress) { $next = $live.Split(';')[0] } }
    $targets = @(
        @('obscura','Obscura DNS',$TunnelDns,''), @('cloudflare','Cloudflare','1.1.1.1','cloudflare-dns.com'), @('controld','Control D','76.76.2.11','p0.freedns.controld.com'),
        @('nextdns','NextDNS',$next,'dns.nextdns.io'), @('dnssb','DNS.SB','185.222.222.222','dot.sb'), @('adguard','AdGuard DNS','94.140.14.14','dns.adguard-dns.com'),
        @('quad9','Quad9','9.9.9.9','dns.quad9.net'))
    $names = @('example.com') * 6
    $n = 0
    $rows = @(foreach ($t in $targets) {
        Test-Cancel
        $n++
        Write-Status 'dnstesting' @{visit=$n; of=$targets.Count; name=$t[1]}
        $times = @()
        try { $times = @(if ($t[3]) { Measure-TlsLookup $t[2] $t[3] $names $source } else { Measure-PlainLookup $t[2] $names $source }) } catch { Write-Verbose $_.Exception.Message }
        # The first lookup can include the provider's own fetch.
        $kept = @($times | Select-Object -Skip 1)
        [pscustomobject]@{provider=$t[0]; name=$t[1]; ms=$(if ($kept.Count) { [math]::Round((Get-Median $kept),1) }); failed=($names.Count-$times.Count)}
    })
    $rows = @($rows | Sort-Object @{Expression={ if ($null -ne $_.ms) { $_.ms } else { 1e9 } }})
    Save-LocalValue 'DnsBenchmark' (ConvertTo-Json @{time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); city=[string]$state.Exit.city_name; server=[string]$state.Exit.provider_id; rows=$rows} -Compress -Depth 4)
    return $rows
}

# Which servers does the chosen provider really look names up from? They differ from the addresses you configure.
function Get-DnsProviderServers {
    $config = Get-DnsTaskConfig
    if (!$config -or $config.temp) { return }
    try {
        $server = @($config.servers)[0]
        $live = [string](Get-NrptServers)
        if ($config.nextdns -and $live -and $live -ne $DnsRelayAddress) { $server = $live.Split(';')[0] }
        $tls = if ($config.nextdns) { 'dns.nextdns.io' }
            elseif ($config.relay) { '' }
            elseif ($config.provider -and $config.provider -ne 'custom') { (Resolve-DnsChoice $config).tls }
            elseif ($config.template) { ([uri]([string]$config.template -replace '\{.*$','')).Host }
        if ((!$tls -and !$config.relay) -or $server -eq $TunnelDns) { return }
        $token = -join (1..24 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
        $names = @("$token.dnsleak.am.i.mullvad.net","$token.dnsleak.am.i.mullvad.net")
        # Through Hopscura's DNS service, this name goes to the same provider as the name in the check itself.
        $null = if ($config.relay) { Measure-PlainLookup $server $names '127.0.0.1' } else { Measure-TlsLookup $server $tls $names '' }
        Start-Sleep -Milliseconds 1000
        Read-Json "https://am.i.mullvad.net/dnsleak/$token" | Where-Object { $_ }
    } catch { Write-Verbose $_.Exception.Message }
}

function Test-CurrentDns {
    if (Test-DnsWorks) { Write-Host 'Lookups work (example.com resolved).' -ForegroundColor Green } else { Write-Warning 'Lookups failed.' }
    $config = Get-DnsTaskConfig
    if (!$config.nextdns) { return }
    $json = (& "$env:SystemRoot\System32\curl.exe" -q -s -L -m 10 https://test.nextdns.io) -join ''
    try {
        $o = $json | ConvertFrom-Json
        if ($o.status -eq 'ok') {
            Write-Host "NextDNS check: in use, protocol $($o.protocol), $(if ($o.profile) { 'your profile is applied' } else { 'no profile' }), server $($o.server)"
        } else { Write-Host "NextDNS check: not using NextDNS (status $($o.status))." }
    } catch { Write-Host 'NextDNS check: no answer.' }
}

function Get-SavedNextDns {
    $item = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    if ($item -and $item.NextDnsProfile -match '^[0-9a-z]{6}$') {
        return [pscustomobject]@{Profile=[string]$item.NextDnsProfile; Device=[string]$item.NextDnsDevice}
    }
    # Set up before profiles were saved: recover it from the active encrypted DNS entry. Windows 10 does not have this command.
    $entry = try { Get-DnsClientDohServerAddress -ServerAddress '45.90.28.0' -ErrorAction SilentlyContinue } catch {}
    if ($entry -and $entry.DohTemplate -match '^https://dns\.nextdns\.io/([0-9a-z]{6})(?:/([A-Za-z0-9\-]+))?$') {
        return [pscustomobject]@{Profile=$Matches[1]; Device=[string]$Matches[2]}
    }
}

function Save-DnsId($Choice) {
    if ($Choice.provider -eq 'nextdns') { Save-LocalValue NextDnsProfile $Choice.id; Save-LocalValue NextDnsDevice $Choice.device }
    elseif ($Choice.provider -eq 'controld') { Save-LocalValue ControlDResolver $Choice.id; Save-LocalValue ControlDDevice $Choice.device }
    elseif ($Choice.provider -eq 'spread') { Save-LocalValue DnsSpread ($Choice.over -join ',') }
}

# -DnsAction, used by the app and the Stream Deck key. -DnsSpec is JSON, or base64 of it for an elevated command line.
function Invoke-DnsAction([string]$Name,[string]$Spec) {
    if ($Spec.Length -gt 4000) { throw 'The DNS request is too long.' }
    if ($Spec -and $Spec[0] -ne '{') { $Spec = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Spec)) }
    $data = if ($Spec) { $Spec | ConvertFrom-Json } else { [pscustomobject]@{} }
    $text = ''
    $ok = $true
    switch ($Name) {
        { $_ -in 'set','custom' } {
            Assert-DnsAllowed ([string]$data.provider) $(if ($Name -eq 'custom') { $data.servers })
            if ($Name -eq 'custom') { Save-CustomDns @($data.servers) ([string]$data.template); $data = @{provider='custom'} }
            $choice = Resolve-DnsChoice $data
            Set-Dns $choice
            Save-DnsId $choice
            $text = if ($choice.provider -eq 'obscura') { 'DNS is back to Obscura''s own.' } else { "DNS set to $($choice.name)." }
            if (Test-Path -LiteralPath $NrptKey) {
                $ok = Test-DnsWorks
                if (!$ok) { $text = "$($choice.name) is set, but lookups are failing. Choose another provider, or Obscura DNS to restore it." }
            } else { $text += ' It applies when Obscura connects.' }
        }
        'pause' {
            $minutes = if ([string]$data.minutes -match '\A[0-9]{1,2}\z') { [int]$data.minutes } else { 5 }
            Suspend-DnsFilter $minutes
            $text = "DNS filter paused for $minutes min."
        }
        'resume' { Resume-DnsFilter; $text = 'DNS filter is back on.' }
        'blocking' {
            $value = [ordered]@{}
            foreach ($k in 'ad','tracker','malware','adult','gambling','socialMedia') { $value[$k] = $data.$k -is [bool] -and $data.$k }
            $null = Invoke-ObscuraService @{setDnsContentBlock=@{value=$value}}
            $text = 'Content blocking saved.'
        }
        'speed' {
            $rows = @(Invoke-DnsSpeedTest)
            $rows | Format-Table name,ms,failed -AutoSize | Out-Host
            $best = $rows | Where-Object { $null -ne $_.ms } | Select-Object -First 1
            if (!$best) { throw 'No DNS provider answered.' }
            $text = "$($best.name) was fastest at $($best.ms) ms."
        }
        default { throw 'Unknown DNS action.' }
    }
    # Only makes the monitor look sooner. The change itself is done.
    try { Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) } catch {}
    Write-Status 'dns' @{text=$text; ok=$ok; mode=$Name}
}

function Read-DnsPreset {
    $catalog = Get-DnsCatalog
    $keys = Get-ListedDns
    for ($i=0; $i -lt $keys.Count; $i++) { Write-Host ("  [{0,2}] {1}" -f ($i+1),$catalog[$keys[$i]].name) }
    $n = Read-Choice 'Provider number (Enter to go back)'
    if ($n -match '^[0-9]{1,2}$' -and [int]$n -ge 1 -and [int]$n -le $keys.Count) { return $keys[[int]$n-1] }
}

function Show-DnsMenu {
    while ($true) {
        $physical = Get-PhysicalAdapter
        $lan = if ($physical) { @((Get-DnsClientServerAddress -InterfaceIndex $physical.Index -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses) } else { @() }
        Write-Host "`nDNS  |  now: $(Format-DnsState)" -ForegroundColor Cyan
        Write-Host '[1] NextDNS Premium, your own profile       - needs your profile ID'
        Write-Host "[2] My network's DNS ($(if ($lan.Count) { $lan -join ', ' } else { 'none found' }), from DHCP)  - outside the VPN"
        Write-Host '[3] Custom servers, optional DNS over HTTPS'
        Write-Host '[4] Obscura default (Mullvad DNS)  - removes custom DNS'
        Write-Host '[5] Control D Premium, your own profile     - needs your resolver ID'
        Write-Host '[6] No account needed: Cloudflare, Control D Free, NextDNS Free, DNS.SB, AdGuard DNS and Quad9'
        Write-Host '[7] Spread: each website sticks to one of several providers, so none of them sees everything'
        Write-Host '[8] Hide my IP address: Oblivious DNS through a relay, slower'
        Write-Host '[P] Pause or resume the DNS filter   [S] Speed test   [T] Test the DNS now in use'
        if ((Get-SavedNextDns) -or (Get-SavedDnsId 'controld')) { Write-Host '[F] Forget the saved NextDNS and Control D IDs on this PC' }
        $c = Read-Choice '[Enter] Back'
        try {
            switch ($c.ToUpperInvariant()) {
                { $_ -in '1','5' } {
                    $provider = if ($c -eq '1') { 'nextdns' } else { 'controld' }
                    $saved = Get-SavedDnsId $provider
                    $id = ''
                    $device = ''
                    if ($saved) {
                        $shown = $saved.Profile + $(if ($saved.Device) { ", device $($saved.Device -replace '--',' ')" } else { '' })
                        if ((Read-Choice "Saved ID: $shown.  [Enter] Use it   [N] Enter a different one") -eq '') { $id = $saved.Profile; $device = $saved.Device -replace '--',' ' }
                    }
                    if (!$id) {
                        $id = Read-Choice $(if ($c -eq '1') { 'NextDNS profile ID (6 characters, my.nextdns.io > Setup)' } else { 'Control D resolver ID (from the endpoint in your dashboard)' })
                        if (!$id) { continue }
                        $device = Read-Choice 'Device name for its logs (optional, Enter to skip)'
                    }
                    $choice = Resolve-DnsChoice @{provider=$provider; id=$id; device=$device}
                    Set-Dns $choice
                    Save-DnsId $choice
                    Test-CurrentDns
                }
                '2' {
                    Assert-DnsAllowed 'network'
                    $choice = Resolve-DnsChoice @{provider='network'}
                    Write-Host 'Lookups will go to your router outside the VPN. Your router''s DNS settings (e.g. NextDNS) apply,'
                    Write-Host 'and the DNS provider sees your home IP address, not the VPN exit.' -ForegroundColor Yellow
                    if ((Read-Choice 'Type YES to use it') -ne 'YES') { continue }
                    Set-Dns $choice
                    Test-CurrentDns
                }
                '3' {
                    $list = @((Read-Choice 'DNS server IP addresses, comma separated') -split '[,; ]+' | Where-Object { $_ })
                    Assert-DnsAllowed 'custom' $list
                    Save-CustomDns $list (Read-Choice 'DNS over HTTPS address, e.g. https://dns.quad9.net/dns-query (Enter for plain DNS)')
                    Set-Dns (Resolve-DnsChoice @{provider='custom'})
                    Test-CurrentDns
                }
                '4' { Remove-CustomDns; Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green; Test-CurrentDns }
                '6' { $key = Read-DnsPreset; if ($key) { Set-Dns (Resolve-DnsChoice @{provider=$key}); Test-CurrentDns } }
                '7' {
                    $keys = Get-ListedDns
                    for ($i=0; $i -lt $keys.Count; $i++) { Write-Host ("  [{0,2}] {1}" -f ($i+1),(Get-DnsCatalog)[$keys[$i]].name) }
                    Write-Host 'Pick providers with the same kind of filter. Otherwise a blocked site depends on which one it lands on.'
                    $n = @((Read-Choice "Numbers of 2 to 8 providers, comma separated (Enter for $(@(Get-SpreadIds @{}) -join ', '))") -split '[,; ]+' | Where-Object { $_ })
                    if (@($n | Where-Object { $_ -notmatch '^[0-9]{1,2}$' -or [int]$_ -lt 1 -or [int]$_ -gt $keys.Count }).Count) { throw 'Enter numbers from the list.' }
                    $choice = Resolve-DnsChoice @{provider='spread'; providers=(@($n | ForEach-Object { $keys[[int]$_-1] }) -join ',')}
                    Set-Dns $choice; Save-DnsId $choice; Test-CurrentDns
                }
                '8' { Set-Dns (Resolve-DnsChoice @{provider='oblivious'}); Test-CurrentDns }
                'P' { if ((Get-DnsInfo).health -eq 'paused') { Resume-DnsFilter } else { Suspend-DnsFilter 5 } }
                'S' { Invoke-DnsSpeedTest | Format-Table @{n='Provider';e={$_.name}},@{n='Lookup, ms';e={$_.ms}},@{n='Failed';e={$_.failed}} -AutoSize | Out-Host }
                'T' { Test-CurrentDns }
                'F' { Remove-ItemProperty -LiteralPath $SettingsKey -Name NextDnsProfile,NextDnsDevice,ControlDResolver,ControlDDevice -ErrorAction SilentlyContinue; Write-Host 'Saved IDs forgotten. Active DNS is unchanged.' -ForegroundColor Green }
                '' { return }
            }
            Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
        } catch { Write-Warning $_.Exception.Message }
    }
}

# ============================================================================================
# Obscura settings
# ============================================================================================
# The app's names for Obscura's own switches.
function Get-ObscuraFlags { @{padding='quicFramePadding'; smallMtu='forceSmallMtu'; tcp='tcpTlsTunnel'; quantum='postQuantumTunnel'} }

# What the app may show. Never the account number: this ends up in a file any program of the user can read.
function Get-ObscuraOptions($Status) {
    $flags = Get-ObscuraFlags
    $known = @($Status.featureFlagKeys)
    $out = @{autoConnect=[bool]$Status.autoConnect; signedIn=[bool]$Status.accountId; lan=(Get-LanAccess)}
    $changed = Get-KeyChanged
    if ($changed) { $out.keyAt = $changed }
    foreach ($k in $flags.Keys) { if ($known -contains $flags[$k]) { $out[$k] = [bool]$Status.featureFlags.($flags[$k]) } }
    $info = $Status.account.account_info
    if ($info) {
        $out.active = [bool]$info.active
        if ($info.current_expiry) { $out.until = 1000*[long]$info.current_expiry }
        if ($info.auto_renews) { $out.renews = 1000*[long]$info.auto_renews }
    }
    return $out
}

# Only the official app refreshes the subscription date, so ask once a day in case it is closed.
function Update-ObscuraAccount($Status,[datetime]$LastTry) {
    if (!$Status.accountId -or ((Get-Date)-$LastTry).TotalHours -lt 1) { return $false }
    if ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()-[long]$Status.account.last_updated_sec -lt 86400) { return $false }
    try { $null = Invoke-ObscuraService @{apiGetAccountInfo=@{}} 5000 } catch {}
    return $true
}

# ---- The WireGuard key
# A new key is used from the next connection. Obscura registers it then and removes the old one, so it takes no extra
# device slot, and the connection in use is left alone. Obscura itself changes the key every 30 days.
function Get-KeyChanged { [long](Get-ItemProperty -LiteralPath $StateKey -Name KeyChanged -ErrorAction SilentlyContinue).KeyChanged }
function Reset-WireGuardKey {
    $null = Invoke-ObscuraService @{rotateWgKey=@{}}
    if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name KeyChanged -Value ([string][DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
}
# Before connecting. The setting is 'daily' or 'connect'. A test of several exits is one connection and uses one key.
# -Idle: from the monitor, so a daily change also reaches connections the official app makes.
function Update-WireGuardKey([switch]$Idle) {
    $when = Read-LocalText 'KeyChange'
    if ($when -eq 'connect') { if ($Idle -or $script:KeyFresh) { return } }
    elseif ($when -eq 'daily') {
        $age = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - (Get-KeyChanged)
        if ($age -ge 0 -and $age -lt 86400000) { return }
    } else { return }
    # An old key is better than no connection.
    try { Reset-WireGuardKey; $script:KeyFresh = $true } catch { Write-Warning "The WireGuard key was not changed: $($_.Exception.Message)" }
}

# ---- Connections opened before the VPN
# Windows keeps an open connection on the adapter it started on, so it would stay outside the VPN until its program
# closes it. Closing it makes the program connect again, now through the tunnel. Windows can only do this for IPv4 TCP.
# The kill switch also stops the rest.
function Select-OutsideConnection($Connections,[string]$Address,[hashtable]$Programs) {
    foreach ($c in $Connections) {
        if ([string]$c.LocalAddress -ne $Address -or [string]$c.State -notin 'Established','SynSent','SynReceived','CloseWait') { continue }
        # Printers, shares and other private addresses are meant to stay outside.
        if ([string]$c.RemoteAddress -match '^(0|10|127|169\.254|192\.168|172\.(1[6-9]|2[0-9]|3[01])|100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])|22[4-9]|2[3-5][0-9])\.') { continue }
        # Obscura's own connection is the tunnel. A program that cannot be named might be it.
        $name = $Programs[[int]$c.OwningProcess]
        if (!$name -or $name -eq 'obscura') { continue }
        $c
    }
}
function Close-OutsideConnection {
    try {
        $address = (Get-PhysicalAdapter).IP
        if (!$address) { return }
        $programs = @{}
        foreach ($process in Get-Process) { $programs[[int]$process.Id] = [string]$process.ProcessName }
        $old = @(Select-OutsideConnection (Get-OpenConnection) $address $programs)
        if (!$old.Count) { return }
        $closed = @($old | Where-Object { (Close-Connection $_) -eq 0 }).Count
        Write-Host "Closed $closed of $($old.Count) connections that were open outside the VPN."
    } catch { Write-Warning "Connections opened before the VPN may still be outside it: $($_.Exception.Message)" }
}
# While Obscura connects: gets ready what is needed right after it, because loading that takes Windows about a second.
function Initialize-NextStep {
    try { Initialize-Tcp; $null = Get-PhysicalAdapter; if ((Get-KillSwitch).on) { Initialize-KillSwitch } } catch {}
}
# Asked from Windows directly: Get-NetTCPConnection takes about a second.
function Get-OpenConnection { Initialize-Tcp; [Hopscura.Tcp]::List() }
function Close-Connection($Connection) {
    Initialize-Tcp
    [Hopscura.Tcp]::Close($Connection.LocalAddress,$Connection.LocalPort,$Connection.RemoteAddress,$Connection.RemotePort)
}
function Initialize-Tcp {
    if (!('Hopscura.Tcp' -as [type])) {
        Add-Type -Namespace Hopscura -Name Tcp -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct Row { public uint State, LocalAddress, LocalPort, RemoteAddress, RemotePort; }
[DllImport("iphlpapi.dll")] static extern uint SetTcpEntry(ref Row row);
static uint Address(string text) { return System.BitConverter.ToUInt32(System.Net.IPAddress.Parse(text).GetAddressBytes(), 0); }
static uint Port(int port) { return (uint)(((port & 255) << 8) | (port >> 8)); }
public static uint Close(string local, int localPort, string remote, int remotePort) {
    var row = new Row { State = 12, LocalAddress = Address(local), LocalPort = Port(localPort), RemoteAddress = Address(remote), RemotePort = Port(remotePort) };
    return SetTcpEntry(ref row);
}
public class Connection { public string LocalAddress, RemoteAddress, State; public int LocalPort, RemotePort, OwningProcess; }
[DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int kind, uint reserved);
static readonly string[] States = { "", "Closed", "Listen", "SynSent", "SynReceived", "Established", "FinWait1", "FinWait2", "CloseWait", "Closing", "LastAck", "TimeWait", "DeleteTCB" };
static string Text(int address) { return new System.Net.IPAddress(System.BitConverter.GetBytes(address)).ToString(); }
static int Number(int port) { return ((port & 255) << 8) | ((port >> 8) & 255); }
public static Connection[] List() {
    int size = 0; uint code = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5, 0);
    // The list can grow between the two calls.
    for (int attempt = 0; attempt < 5 && code == 122; attempt++) {
        size += 4096; IntPtr table = Marshal.AllocHGlobal(size);
        try {
            code = GetExtendedTcpTable(table, ref size, false, 2, 5, 0);
            if (code != 0) continue;
            var all = new Connection[Marshal.ReadInt32(table)];
            for (int i = 0; i < all.Length; i++) {
                int at = 4 + i * 24, state = Marshal.ReadInt32(table, at);
                all[i] = new Connection { State = state > 0 && state < States.Length ? States[state] : "", LocalAddress = Text(Marshal.ReadInt32(table, at + 4)), LocalPort = Number(Marshal.ReadInt32(table, at + 8)),
                    RemoteAddress = Text(Marshal.ReadInt32(table, at + 12)), RemotePort = Number(Marshal.ReadInt32(table, at + 16)), OwningProcess = Marshal.ReadInt32(table, at + 20) };
            }
            return all;
        } finally { Marshal.FreeHGlobal(table); }
    }
    throw new System.ComponentModel.Win32Exception((int)code);
}
'@
    }
}

# ---- Local networks behind the router
# Windows sends the network this PC is on past the VPN by itself. Every other private range goes into the tunnel.
# Obscura has a setting for this, but on Windows it does nothing, so Hopscura adds the routes. They are wider than the
# tunnel's own address and its DNS server, so those stay inside. Windows forgets them on a restart.
function Get-LanAccess { (Get-ItemProperty -LiteralPath $StateKey -Name LanAccess -ErrorAction SilentlyContinue).LanAccess -eq '1' }
function Sync-LanRoutes([bool]$Connected) {
    $ranges = '10.0.0.0/8','172.16.0.0/12','192.168.0.0/16'
    $mark = 4711                                 # The metric says which routes are ours.
    $router = if ($Connected -and (Get-LanAccess)) { Get-PhysicalAdapter }
    if ($router -and (!$router.Hop -or $router.Hop -eq '0.0.0.0')) { $router = $null }
    $there = @(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix $ranges -PolicyStore ActiveStore -ErrorAction SilentlyContinue)
    $kept = @(foreach ($route in $there) {
        if ($route.RouteMetric -eq $mark -and !($router -and $route.ifIndex -eq $router.Index -and $route.NextHop -eq $router.Hop)) {
            Remove-NetRoute -DestinationPrefix $route.DestinationPrefix -InterfaceIndex $route.ifIndex -NextHop $route.NextHop -PolicyStore ActiveStore -Confirm:$false -ErrorAction Stop
        } else { $route.DestinationPrefix }      # Including one somebody else made: theirs wins.
    })
    if (!$router) { return }
    foreach ($range in $ranges) {
        if ($range -in $kept) { continue }
        $null = New-NetRoute -DestinationPrefix $range -InterfaceIndex $router.Index -NextHop $router.Hop -RouteMetric $mark -PolicyStore ActiveStore -ErrorAction Stop
    }
}

function Invoke-ObscuraSetting([string]$Name,[bool]$On) {
    $flags = Get-ObscuraFlags
    if ($Name -eq 'reconnect') {
        $before = Get-ObscuraState
        if ($before.State -ne 'connected') { throw 'Obscura is not connected. Your settings apply when it connects.' }
        Write-Status 'connecting' @{server=[string]$before.Exit.provider_id; city=[string]$before.Exit.city_name}
        $s = Invoke-ObscuraReconnect | Select-Object -Last 1
        $script:KeyFresh = $false
        Write-Status 'connected' @{killError=(Use-KillSwitch); exit=[string]$s.Exit.id; server=[string]$s.Exit.provider_id
            city=[string]$s.Exit.city_name; country=([string]$s.Exit.country_code).ToUpperInvariant()}
        return
    }
    if ($Name -eq 'rotateKey') {
        Reset-WireGuardKey
        $text = 'WireGuard key rotated. The new one is used from the next connection.'
    } elseif ($Name -eq 'lan') {
        if (!(Test-Path -LiteralPath $StateKey)) { $null = New-Item -Path $StateKey -Force }
        Set-ItemProperty -LiteralPath $StateKey -Name LanAccess -Value ([string][int]$On)
        Sync-LanRoutes ((Get-ObscuraState).State -eq 'connected')
        $text = if ($On) { 'Local networks behind your router go outside the VPN while you are connected.' } else { 'Only your own network is reachable outside the VPN.' }
        if ($On -and (Get-KillSwitch).on -and !(Get-KillSwitch).lan) { $text += ' The kill switch still blocks them, because it is set to block the local network.' }
    } elseif ($Name -eq 'autoConnect') {
        $null = Invoke-ObscuraService @{setAutoConnect=@{enable=$On}}
        $text = "Obscura app: connect when it opens is $(if ($On) { 'on' } else { 'off' })."
    } else {
        $label = @{padding='Packet padding'; smallMtu='Small MTU compatibility'; tcp='TCP/TLS tunnel'; quantum='Post-quantum tunnel'}[$Name]
        if (!$label) { throw 'Unknown Obscura setting.' }
        # Obscura ignores a name it does not know, so check that it does, and that the change was kept.
        if (@((Get-ObscuraStatus).featureFlagKeys) -notcontains $flags[$Name]) { throw 'This version of Obscura does not have that setting. Update Obscura.' }
        $null = Invoke-ObscuraService @{setFeatureFlag=@{flag=$flags[$Name]; active=$On}}
        $now = Get-ObscuraStatus
        if ([bool]$now.featureFlags.($flags[$Name]) -ne $On) { throw 'Obscura did not keep the change.' }
        $text = "$label is $(if ($On) { 'on' } else { 'off' })$(if (!$now.vpnStatus.PSObject.Properties['disconnected']) { '. Reconnect to use the change' } else { ' for the next connection' })."
    }
    try { Set-DnsState DnsChanged ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) } catch {}     # The monitor reads Obscura again at once.
    Write-Host $text
    Write-Status 'obscura' @{text=$text; ok=$true; mode=$Name}
}

function Show-SettingsMenu {
    $blocks = [ordered]@{ad='Ads'; tracker='Trackers'; malware='Malware'; adult='Adult'; gambling='Gambling'; socialMedia='Social media'}
    # killSwitch is omitted: Obscura only implements it on Linux.
    $flags = [ordered]@{tcpTlsTunnel='TCP fallback instead of QUIC (for networks that block UDP)'; postQuantumTunnel='Post-quantum tunnel'
        quicFramePadding='QUIC frame padding'; forceSmallMtu='Small packet size (MTU)'}
    while ($true) {
        $status = Get-ObscuraStatus
        $current = $status.dnsContentBlock
        Write-Host "`nOBSCURA SETTINGS" -ForegroundColor Cyan
        Write-Host 'Content blocking (Mullvad DNS filters; no effect while custom DNS is set):'
        $i = 0
        $keys = @()
        foreach ($k in $blocks.Keys) { $i++; $keys += "b:$k"; Write-Host ("  [{0}] {1,-14} {2}" -f $i,$blocks[$k],$(if ($current.$k) { 'On' } else { 'Off' })) }
        Write-Host 'Experimental (Obscura feature flags, apply on the next connect):'
        foreach ($k in $flags.Keys) { $i++; $keys += "f:$k"; Write-Host ("  [{0}] {1,-58} {2}" -f $i,$flags[$k],$(if ($status.featureFlags.$k) { 'On' } else { 'Off' })) }
        Write-Host ("  [A] Connect when the official Obscura app opens     {0}" -f $(if ($status.autoConnect) { 'On' } else { 'Off' }))
        Write-Host '  [K] Rotate WireGuard key'
        Write-Host ("  [W] Rotate it by itself                            {0}" -f $(switch (Read-LocalText 'KeyChange') { 'daily' { 'Daily' } 'connect' { 'Every connection' } default { 'Every 30 days, by Obscura' } }))
        Write-Host ("  [L] Reach local networks behind your router        {0}" -f $(if (Get-LanAccess) { 'On' } else { 'Off' }))
        Write-Host '  [R] Reconnect now to apply changes'
        $c = Read-Choice '[Enter] Back'
        try {
            if ($c -eq '') { return }
            if ($c -match '^[0-9]+$' -and [int]$c -ge 1 -and [int]$c -le $keys.Count) {
                $kind,$name = $keys[[int]$c-1].Split(':')
                if ($kind -eq 'b') {
                    $value = [ordered]@{}
                    foreach ($k in $blocks.Keys) { $value[$k] = [bool]$current.$k }
                    $value[$name] = !$value[$name]
                    $null = Invoke-ObscuraService @{setDnsContentBlock=@{value=$value}}
                } else {
                    $null = Invoke-ObscuraService @{setFeatureFlag=@{flag=$name; active=![bool]$status.featureFlags.$name}}
                }
            } elseif ($c -eq 'A' -or $c -eq 'a') {
                $null = Invoke-ObscuraService @{setAutoConnect=@{enable=![bool]$status.autoConnect}}
            } elseif ($c -eq 'K' -or $c -eq 'k') {
                Reset-WireGuardKey
                Write-Host 'WireGuard key rotated. It is used from the next connect.' -ForegroundColor Green
            } elseif ($c -eq 'W' -or $c -eq 'w') {
                $pick = Read-Choice '[1] Daily   [2] Every connection   [3] Leave it to Obscura'
                if ($pick -in '1','2','3') { Save-LocalValue 'KeyChange' @{'1'='daily'; '2'='connect'; '3'=''}[$pick] }
            } elseif ($c -eq 'L' -or $c -eq 'l') {
                Invoke-ObscuraSetting 'lan' (!(Get-LanAccess))
            } elseif ($c -eq 'R' -or $c -eq 'r') { $null = Invoke-ObscuraReconnect }
        } catch { Write-Warning $_.Exception.Message }
    }
}

# ============================================================================================
# Connect to one exit by its Obscura id (the Stream Deck dial picks exits this way)
# ============================================================================================
function Connect-ExitById([string]$Id) {
    if ($Id -notmatch '^[a-z0-9][a-z0-9-]{2,63}$') { throw "'$Id' is not an Obscura exit id, e.g. mullvad-nl-ams-wg-005." }
    Start-ListDownload @("$ObscuraApi/exits2"; if ($HostSet.Count -or $Filter.Owned) { $MullvadApi })
    $x = @((Read-Catalog "$ObscuraApi/exits2" 'exits').exits) | Where-Object { $_.id -eq $Id } | Select-Object -First 1
    if (!$x) { throw "Obscura has no exit $Id." }
    $code = ([string]$x.country_code).ToUpperInvariant()
    if ($InheritedCountry -and $code -ne $InheritedCountry) {
        throw "Strict mode blocked exit outside $InheritedCountry. Choose a new route first."
    }
    if ($code -notmatch '^[A-Z]{2}$' -or ($IncludeSet.Count -and !$IncludeSet.Contains($code)) -or $ExcludeSet.Contains($code) -or
        (($ProfileName -or $Where) -and !$BothHops -and !$IncludeSet.Count -and (($code -eq $OriginCode) -ne ($Where -eq 'Local')))) {
        throw 'Selected exit does not match the route. Refresh the picker.'
    }
    if ($HostSet.Count -or $Filter.Owned) {
        $servers = (Read-Catalog $MullvadApi 'mullvad').wireguard.relays
        Assert-KnownHost $HostSet $servers
        $server = $servers | Where-Object { $_.hostname -eq $x.provider_id } | Select-Object -First 1
        if ($Filter.Owned -and !$server.owned) { throw 'Mullvad does not own the server of that exit, and your settings allow only servers it owns.' }
        $hosted = [string]$server.provider
        if ($HostSet.Count -and (!$hosted -or $HostSet.Contains($hosted))) { throw "That exit is at $(if ($hosted) { $hosted } else { 'an unknown hosting company' }), and your settings avoid $(@($HostSet) -join ', ')." }
    }
    Invoke-ConnectExit ([pscustomobject]@{Total=$null; Exit=[pscustomobject]@{ID=[string]$x.id; Server=[string]$x.provider_id
        City=[string]$x.city_name; Code=([string]$x.country_code).ToUpperInvariant()}})
}

# ============================================================================================
# Automation: untrusted networks, profiles per program, schedules. The monitor runs these.
# ============================================================================================
# Settings live in the user's own registry key, so they are treated as untrusted. They can only pick a saved profile
# or a listed DNS provider, and every job still goes through the checks in run.ps1.
$ProfilePattern = '\A[A-Za-z0-9_-]{1,32}\z'

function Read-LocalText([string]$Name) { ([string](Get-ItemProperty -LiteralPath $SettingsKey -Name $Name -ErrorAction SilentlyContinue).$Name).Trim('"') }
function Get-RunningApps { @([Diagnostics.Process]::GetProcesses() | ForEach-Object { $_.ProcessName; $_.Dispose() }) }
function New-ConnectJob([string]$Name) {
    if ($Name) { return @{action='connect'; profile=$Name} }
    return @{action='connect'; where='International'; privacyMode=$true}
}

function Get-LastProfile {
    $name = Resolve-ProfileName (Read-LocalText 'LastProfile')
    if ($name -match $ProfilePattern -and (Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue)) { return $name }
    return ''
}

# The first rule whose program is running. The order in the list is the priority.
function Get-AppRule($Rules,$Running) {
    foreach ($rule in $Rules) {
        if ([string]$rule.app -match '\A[^\\/:*?"<>|]{1,100}\.exe\z' -and [string]$rule.profile -match $ProfilePattern -and
            ([string]$rule.app -replace '\.exe\z','') -in $Running) { return $rule }
    }
}

# The schedule to run now. One missed by more than 10 minutes, because the PC slept, waits for its next day.
function Get-DueSchedule($Items,[datetime]$Now,$Done) {
    foreach ($item in $Items) {
        if ($item.on -eq $false -or [string]$item.id -notmatch '\A[a-z0-9]{1,16}\z' -or [string]$item.time -notmatch '\A([01][0-9]|2[0-3]):[0-5][0-9]\z' -or
            [string]$item.days -notmatch '\A[01]{7}\z') { continue }
        if ($item.kind -eq 'connect') { if ($item.profile -and [string]$item.profile -notmatch $ProfilePattern) { continue } }
        elseif ($item.kind -ne 'dns' -or $item.provider -eq 'network' -or [string]$item.provider -notmatch '\A[a-z0-9-]{3,40}\z') { continue }
        foreach ($day in $Now.Date,$Now.Date.AddDays(-1)) {
            $at = $day + [TimeSpan]::Parse($item.time)
            $late = ($Now-$at).TotalMinutes
            if ($late -lt 0 -or $late -ge 10 -or $item.days[([int]$day.DayOfWeek + 6) % 7] -ne '1') { continue }
            $stamp = $at.ToString('yyyy-MM-dd HH:mm')
            if ($Done.([string]$item.id) -ne $stamp) { return [pscustomobject]@{Item=$item; Stamp=$stamp} }
        }
    }
}

# What this connection was made for, so automation does not reconnect to something already in use.
# The profile this connection was made with. The one chosen last if it was made without, or somewhere else.
function Get-UsedProfile($State) {
    $active = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
    $name = Resolve-ProfileName $active.profile
    if ($active -and $active.exit -ceq [string]$State.Exit.id -and $name -match $ProfilePattern -and
        (Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue)) { return $name }
    return Get-LastProfile
}
function Test-ActiveProfile([string]$Name,$State) {
    $active = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
    return [bool]($active -and $State.State -eq 'connected' -and $active.exit -eq $State.Exit.id -and (Resolve-ProfileName $active.profile) -eq (Resolve-ProfileName $Name))
}

# After every successful connection. Returns a kill switch problem, or nothing.
function Complete-Connection([string]$Id) {
    $script:KeyFresh = $false
    try { Sync-LanRoutes $true } catch { Write-Warning "Local network access: $($_.Exception.Message)" }
    Close-OutsideConnection
    try { Save-LocalValue 'ActiveProfile' (ConvertTo-Json @{exit=$Id; profile=(Resolve-ProfileName $ProfileName); hosts=(@($HostSet | Where-Object { $_ }) -join ','); owned=[bool]$Filter.Owned} -Compress) } catch {}
    return Use-KillSwitch
}

# True while a Hopscura job runs, and for 15 seconds after it. -Now leaves out those seconds.
function Test-JobRunning([switch]$Now) {
    try {
        $job = [IO.File]::ReadAllText((Join-Path $env:LOCALAPPDATA 'Hopscura\run.json')) | ConvertFrom-Json
        $time = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
        if ($job.done) { return !$Now -and [math]::Abs($time-$job.done) -lt 15000 }
        return $time-$job.time -lt 1200000 -and [bool](Get-Process -Id $job.pid -ErrorAction SilentlyContinue)
    } catch { return $false }
}

function New-Automation { @{running=@(); runningAt=[datetime]::MinValue; note=''; noteAt=0; offer=$null; app=''; back=$null; pending=$null; quiet=0; guard=''; guardTry=$null
    exit=''; since=[datetime]::MinValue; flow=1e6; lull=0; hold=[datetime]::MinValue; rotateAt=$null} }
function Set-AutomationNote($Auto,[string]$Text) { $Auto.note = $Text; $Auto.noteAt = [DateTimeOffset]::Now.ToUnixTimeMilliseconds() }

# How the last task ended. Its status is beside the monitor's own.
function Get-LastRun { try { [IO.File]::ReadAllText([IO.Path]::Combine([IO.Path]::GetDirectoryName($StatusFile),'status.json')) | ConvertFrom-Json } catch {} }

# On joining a network that is not trusted, connect once. Disconnecting or cancelling by hand afterwards is respected.
# A task that failed is tried again after 1, 2, 5 and 10 minutes: a hotel's sign-in page can block everything at first.
# -Service is 'stopped' when Obscura's service is and connecting starts it.
# -Binding is the profile linked to this network. The link asks for the first connection itself, and only the tries after it come from here.
function Update-NetworkGuard($Auto,[string]$Network,$State,[string]$Service,[datetime]$Now = (Get-Date),[string]$Binding) {
    if ((Read-LocalText 'NetworkGuard') -ne '1' -or !$Network -or
        $Network -cin @(Read-LocalList 'TrustedNetworks' | ForEach-Object { [string]$_ })) { $Auto.guard = ''; $Auto.guardTry = $null; return }
    if ($Auto.guard -ceq $Network) { return }
    if (!$Auto.guardTry -or $Auto.guardTry.network -cne $Network) { $Auto.guardTry = @{network=$Network; count=0; sent=0L; next=[datetime]::MinValue; silent=0} }
    $try = $Auto.guardTry
    if ($State.State -eq 'connected') { $Auto.guard = $Network; return }
    if (!$try.count -and $Binding) { $try.count = 1; $try.sent = [DateTimeOffset]::Now.ToUnixTimeMilliseconds(); $try.next = $Now.AddMinutes(1); return }
    if ($try.count) {
        # Obscura keeps trying by itself now, until somebody stops it.
        if ($State.State -eq 'connecting') { $Auto.guard = $Network; return }
        $last = Get-LastRun
        if ($last.time -ge $try.sent -and $last.stage -in 'connected','disconnected','cancelled') { $Auto.guard = $Network; return }
        if ($Now -lt $try.next) { return }
        if ($try.count -ge 5) {
            $Auto.guard = $Network
            Set-AutomationNote $Auto 'This network is not trusted, but connecting failed five times. You are not protected.'
            return
        }
    }
    if (!$State -and $Service -ne 'stopped') {
        # It can be silent for a moment while it starts.
        if (++$try.silent -eq 3) { Set-AutomationNote $Auto 'This network is not trusted, but Obscura does not answer. You are not protected.' }
        return
    }
    if ($State -and $State.State -ne 'disconnected') { return }
    $sent = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    if (Send-Request ((New-ConnectJob $(if ($Binding) { Resolve-ProfileName $Binding } else { Get-LastProfile })) + @{why='guard'})) {
        $try.sent = $sent
        $try.next = $Now.AddMinutes(@(1,2,5,10,1)[$try.count++])
        Set-AutomationNote $Auto "$(if ($try.count -gt 1) { 'Trying again to connect' } else { 'Connecting' }) because this network is not trusted."
    }
}

# A rule asks first, unless it is set to switch by itself. Switching drops the connection for a moment, so an automatic
# one waits for five quiet seconds. It gives up after two minutes instead of interrupting a download.
function Update-AppProfile($Auto,$State,$Bits,[datetime]$Now) {
    # Follow a rename at once. Another profile may take the old name before the program closes.
    if ($Auto.back) { $Auto.back = Resolve-ProfileName $Auto.back }
    if ($Auto.pending) { $Auto.pending.profile = Resolve-ProfileName $Auto.pending.profile }
    $rules = @(Read-LocalList 'AppProfiles')
    if ($rules.Count -and ($Now-$Auto.runningAt).TotalSeconds -ge 5) { $Auto.running = Get-RunningApps; $Auto.runningAt = $Now }
    $rule = if ($rules.Count) { Get-AppRule $rules $Auto.running }
    $app = if ($rule) { [string]$rule.app } else { '' }
    if ($app -cne $Auto.app) {
        $Auto.pending = $null; $Auto.offer = $null
        if ($State.State -eq 'connected') {
            if ($rule) {
                if ($null -eq $Auto.back) { $Auto.back = Get-UsedProfile $State }
                $Auto.pending = @{profile=[string]$rule.profile; app=$app; auto=($rule.auto -eq $true); opened=$true}
            } elseif ($null -ne $Auto.back) {
                $old = $rules | Where-Object { $_.app -ceq $Auto.app } | Select-Object -First 1
                # Only undo a switch that happened and is still in use.
                if ($old -and (Test-ActiveProfile ([string]$old.profile) $State)) {
                    $Auto.pending = @{profile=$Auto.back; app=$Auto.app; auto=($old.auto -eq $true); opened=$false}
                }
                $Auto.back = $null
            }
        } elseif (!$rule) { $Auto.back = $null }
        $Auto.app = $app; $Auto.quiet = 0
        if ($Auto.pending) {
            if (Test-ActiveProfile $Auto.pending.profile $State) { $Auto.pending = $null }
            else { $Auto.pending.at = $Now; $Auto.pending.id = [guid]::NewGuid().ToString('N') }
        }
    }
    $p = $Auto.pending
    if (!$p) { $Auto.offer = $null; return }
    if ($State.State -ne 'connected' -or ($Now-$p.at).TotalSeconds -gt $(if ($p.auto) { 120 } else { 300 })) {
        if ($p.auto) { Set-AutomationNote $Auto "Did not switch for $($p.app): the connection stayed busy." }
        $Auto.pending = $null; $Auto.offer = $null
        return
    }
    $go = $false
    if ($p.auto) {
        $Auto.quiet = if ($null -ne $Bits -and $Bits -lt 1e6) { $Auto.quiet + 1 } else { 0 }
        $go = $Auto.quiet -ge 5
    } else {
        $Auto.offer = @{id=$p.id; app=$p.app; profile=$p.profile; opened=$p.opened}
        $answer = Read-LocalText 'AppAnswer'
        if ($answer -eq "$($p.id) no") { $Auto.pending = $null; $Auto.offer = $null; return }
        $go = $answer -eq "$($p.id) yes"
    }
    if ($go -and (Send-Request ((New-ConnectJob $p.profile) + @{why=$(if ($p.opened) { 'program' } else { 'programend' })}))) {
        Set-AutomationNote $Auto "$(if ($p.opened) { 'Switching for' } else { 'Switching back after' }) $($p.app)."
        $Auto.pending = $null; $Auto.offer = $null
    }
}

# A new exit every few hours, within the same profile. Moving drops the connection, so it waits until almost nothing has
# been moving for over a minute. A call or a game uses more than this. $Auto.flow is a running average in bits a second.
# Background traffic comes in bursts and can keep that average up all day. So a move that is half an hour late takes
# eight quiet seconds in a row instead. Calls, games and downloads rarely leave a gap like that.
function Update-Rotation($Auto,$State,$Bits,[datetime]$Now) {
    $hours = 0
    $null = [int]::TryParse((Read-LocalText 'RotateHours'),[ref]$hours)
    $Auto.rotateAt = $null
    if ($hours -lt 1 -or $hours -gt 24 -or $State.State -ne 'connected') { $Auto.exit = ''; $Auto.flow = 1e6; $Auto.lull = 0; return }
    $id = [string]$State.Exit.id
    if ($Auto.exit -cne $id) {
        # The time survives restarting the app, but not a night with the PC off.
        $saved = try { Read-LocalText 'RotateFrom' | ConvertFrom-Json } catch {}
        $ms = [DateTimeOffset]::new($Now).ToUnixTimeMilliseconds()
        $age = if ($saved -and $saved.exit -ceq $id) { $ms - [long]$saved.time } else { -1 }
        $Auto.exit = $id; $Auto.flow = 1e6; $Auto.lull = 0
        if ($age -ge 0 -and $age -le ($hours+2)*3600000) { $Auto.since = $Now.AddMilliseconds(-$age) }
        else { $Auto.since = $Now; Save-LocalValue 'RotateFrom' (ConvertTo-Json @{exit=$id; time=$ms} -Compress) }
    }
    if ($null -ne $Bits) { $Auto.flow = 0.967*$Auto.flow + 0.033*$Bits }
    $Auto.lull = if ($null -ne $Bits -and $Bits -lt 64000) { $Auto.lull + 1 } else { 0 }
    $due = $Auto.since.AddHours($hours)
    $Auto.rotateAt = [DateTimeOffset]::new($due).ToUnixTimeMilliseconds()
    # A program with its own profile is open, or a question about one is waiting.
    if ($Now -lt $due -or $Now -lt $Auto.hold -or $Auto.app -or $Auto.pending) { return }
    if ($Auto.flow -gt 64000 -and ($Now -lt $due.AddMinutes(30) -or $Auto.lull -lt 8)) { return }
    if (Send-Request ((New-ConnectJob (Get-UsedProfile $State)) + @{newExit=$true; why='rotate'; about="$hours"})) {
        $Auto.hold = $Now.AddMinutes(30)
        Set-AutomationNote $Auto 'Moving to a new exit, as set under Automation.'
    }
}

function Update-Schedule($Auto,$State,$Dns,[datetime]$Now) {
    $items = @(Read-LocalList 'Schedules')
    if (!$items.Count) { return }
    $done = try { Read-LocalText 'ScheduleRuns' | ConvertFrom-Json } catch {}
    $due = Get-DueSchedule $items $Now $done
    if (!$due) { return }
    $item = $due.Item
    $skip = $false
    if ($item.kind -eq 'connect') {
        $skip = Test-ActiveProfile ([string]$item.profile) $State
        $job = (New-ConnectJob ([string]$item.profile)) + @{why='schedule'; about=[string]$item.time}
        $text = "Scheduled for $($item.time): connecting$(if ($item.profile) { " with $($item.profile)" })."
    } else {
        $skip = $Dns -and $Dns.provider -eq $item.provider
        $job = @{action='dns'; mode='set'; provider=[string]$item.provider; why='schedule'; about=[string]$item.time}
        $text = "Scheduled for $($item.time): changing DNS."
    }
    if (!$skip) { if (!(Send-Request $job)) { return }; Set-AutomationNote $Auto $text }
    # Keep only schedules that still exist.
    $runs = @{}
    foreach ($known in $items) { $id = [string]$known.id; if ($id -and $done.$id) { $runs[$id] = $done.$id } }
    $runs[[string]$item.id] = $due.Stamp
    Save-LocalValue 'ScheduleRuns' (ConvertTo-Json $runs -Compress)
}

# ============================================================================================
# What the PC remembers: a summary per day, and how each exit does at different times of day
# ============================================================================================
# Time counts only while Hopscura is watching. Nothing here leaves the PC.
$DayLimit = 35; $HourLimit = 240
function Get-DayPart([datetime]$When) { [int][math]::Floor($When.Hour/4) }

function New-Ledger { @{day=$null; seen=$null; last=''; samples=[Collections.Generic.List[object]]::new(); saved=[datetime]::MinValue} }
function New-Day([datetime]$Now) { @{d=$Now.ToString('yyyy-MM-dd'); up=0.0; off=0.0; drops=0; ms=0.0; n=0; fail=0; exits=@{}} }

# Once per monitor pass. $Expected: a Hopscura job is changing the connection, so losing it is not a drop.
function Add-Moment($Ledger,[datetime]$Now,[string]$State,[string]$Server,[bool]$Expected) {
    $passed = if ($Ledger.seen) { ($Now-$Ledger.seen).TotalSeconds } else { 0 }
    $Ledger.seen = $Now
    if ($Ledger.day -and $Ledger.day.d -ne $Now.ToString('yyyy-MM-dd')) { Save-Ledger $Ledger $Now }
    if (!$Ledger.day) { $Ledger.day = New-Day $Now }
    $day = $Ledger.day
    # A long gap means the PC slept. Nobody knows what happened then.
    if ($passed -gt 0 -and $passed -le 30) {
        if ($State -eq 'connected') { $day.up += $passed; if ($Server) { $day.exits[$Server] = $passed + [double]$day.exits[$Server] } }
        elseif ($State) { $day.off += $passed }
        # Obscura says "connecting" while it retries by itself, and "disconnected" when someone asked for it.
        if ($Ledger.last -eq 'connected' -and $State -eq 'connecting' -and !$Expected) { $day.drops++ }
    }
    $Ledger.last = $State
}

function Add-LedgerSample($Ledger,[string]$Server,$Ms,[datetime]$Now) {
    if (!$Ledger.day) { $Ledger.day = New-Day $Now }
    if ($null -eq $Ms) { $Ledger.day.fail++ } else { $Ledger.day.ms += $Ms; $Ledger.day.n++ }
    if ($Server) { $Ledger.samples.Add(@{x=$Server; b=(Get-DayPart $Now); ms=$Ms}) }
}

function Merge-Day($Days,$New) {
    $rows = @($Days | Where-Object { $_ -and [string]$_.d -match '\A\d{4}-\d\d-\d\d\z' })
    $old = $rows | Where-Object { $_.d -eq $New.d } | Select-Object -First 1
    $exits = @{}
    if ($old -and $old.exits) { foreach ($e in $old.exits.PSObject.Properties) { $exits[$e.Name] = [double]$e.Value } }
    foreach ($k in $New.exits.Keys) { $exits[$k] = [math]::Round([double]$exits[$k] + $New.exits[$k]) }
    $row = [ordered]@{d=$New.d}
    foreach ($k in 'up','off','drops','ms','n','fail') { $row[$k] = [math]::Round([double]$old.$k + $New[$k]) }
    $row.exits = $exits
    @([pscustomobject]$row) + @($rows | Where-Object { $_.d -ne $New.d }) | Sort-Object d -Descending | Select-Object -First $DayLimit
}

# A running average per exit and four-hour block. Old readings fade once there are 200.
function Merge-Hours($Hours,$Samples,[string]$Today) {
    $table = @{}
    foreach ($h in $Hours) { if ($h -and [string]$h.x -match '\A[a-z0-9-]{3,64}\z' -and [string]$h.b -match '\A[0-5]\z') { $table["$($h.x)|$($h.b)"] = @{x=[string]$h.x; b=[int]$h.b; n=[int]$h.n; ms=[double]$h.ms; f=[int]$h.f; t=[string]$h.t} } }
    foreach ($s in $Samples) {
        $k = "$($s.x)|$($s.b)"
        if (!$table[$k]) { $table[$k] = @{x=$s.x; b=$s.b; n=0; ms=0.0; f=0; t=$Today} }
        $h = $table[$k]; $h.t = $Today
        if ($null -eq $s.ms) { $h.f++ } else { $h.n = [math]::Min(200,$h.n+1); $h.ms = [math]::Round($h.ms + ($s.ms-$h.ms)/$h.n,2) }
    }
    $table.Values | ForEach-Object { [pscustomobject]$_ } | Sort-Object @{Expression='t';Descending=$true},@{Expression='n';Descending=$true} | Select-Object -First $HourLimit
}

function Save-Ledger($Ledger,[datetime]$Now) {
    if ($Ledger.day -and ($Ledger.day.up + $Ledger.day.off + $Ledger.day.n + $Ledger.day.fail) -gt 0) {
        Save-LocalValue 'Days' (ConvertTo-Json -InputObject @(Merge-Day @(Read-LocalList 'Days') $Ledger.day) -Compress -Depth 4)
    }
    if ($Ledger.samples.Count) {
        Save-LocalValue 'ExitHours' (ConvertTo-Json -InputObject @(Merge-Hours @(Read-LocalList 'ExitHours') $Ledger.samples $Now.ToString('yyyy-MM-dd')) -Compress)
        $Ledger.samples.Clear()
    }
    $Ledger.day = $null; $Ledger.saved = $Now
}

# Exit server -> what is known about this part of the day. Needs five minutes of readings from the last 30 days.
# "busy" means clearly slower now than the same exit usually is.
function Get-HourScores($Hours,[datetime]$Now) {
    $part = Get-DayPart $Now
    $since = $Now.AddDays(-30).ToString('yyyy-MM-dd')
    $scores = @{}
    foreach ($group in @($Hours | Where-Object { $_ -and $_.n -ge 15 -and [string]$_.t -ge $since } | Group-Object x)) {
        $now4 = $group.Group | Where-Object { $_.b -eq $part } | Select-Object -First 1
        if (!$now4) { continue }
        $rest = @($group.Group | Where-Object { $_.b -ne $part })
        $usual = if ($rest.Count) { ($rest | ForEach-Object { $_.n*$_.ms } | Measure-Object -Sum).Sum / ($rest | Measure-Object n -Sum).Sum }
        $scores[$group.Name] = @{ms=[double]$now4.ms; busy=($null -ne $usual -and $now4.ms -gt 1.3*$usual+10)}
    }
    return $scores
}

# ============================================================================================
# Monitor: Obscura's state and the latency through the tunnel, for the Stream Deck key or a terminal
# ============================================================================================
# The latency limit is the user's: baseline + SlowPercent % + SlowExtraMs. Default 50 % + 20 ms.
function Read-SlowLimits {
    $saved = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    $limits = @{percent=50; extra=20}
    if ("$($saved.SlowPercent)" -match '^[0-9]{1,3}$' -and [int]$saved.SlowPercent -le 300) { $limits.percent = [int]$saved.SlowPercent }
    if ("$($saved.SlowExtraMs)" -match '^[0-9]{1,3}$' -and [int]$saved.SlowExtraMs -ge 5 -and [int]$saved.SlowExtraMs -le 500) { $limits.extra = [int]$saved.SlowExtraMs }
    return $limits
}

# After at least 8 samples a connection gets a warning for one of two reasons. $null = failed sample.
#   loss     3 of the last 5 samples failed
#   latency  the median of the last 5 is above the limit, counted from the median of the first 3 that worked
# health stays 'slow' for both, so switching and temporary exclusions treat them alike.
function Get-HealthReport($Samples,[int]$Percent = 50,[int]$Extra = 20) {
    # Plain loops: Where-Object skips $null items, and $null is how a failed sample is recorded.
    $all = @($Samples)
    $report = @{health='ok'; reason=''; baseline=$null; recent=$null; limit=$null; failedProbes=0; probeWindow=0; ready=($all.Count -ge 8)}
    if (!$all.Count) { return $report }
    $window = [math]::Min(5,$all.Count)
    $failed = 0
    $ok = @(foreach ($v in $all[($all.Count-$window)..($all.Count-1)]) { if ($null -eq $v) { $failed++ } else { $v } })
    $report.failedProbes = $failed
    $report.probeWindow = $window
    if ($ok.Count) { $report.recent = [int][math]::Round((Get-Median $ok)) }
    $limit = $null
    $base = @(foreach ($v in $all) { if ($null -ne $v) { $v } })
    if ($base.Count -ge 3) {
        $median = Get-Median $base[0..2]
        $limit = $median*(1 + $Percent/100.0) + $Extra
        $report.baseline = [int][math]::Round($median)
        $report.limit = [int][math]::Round($limit)
    }
    if (!$report.ready) { return $report }
    if ($failed -ge 3) { $report.health = 'slow'; $report.reason = 'loss' }
    elseif ($null -ne $limit -and $ok.Count -ge 3 -and (Get-Median $ok) -gt $limit) { $report.health = 'slow'; $report.reason = 'latency' }
    return $report
}

# Keeps the last samples and the first three that worked, which are the baseline.
function Add-HealthSample($Samples,$Ms) {
    $Samples.Add($Ms)
    if ($Samples.Count -le 40) { return }
    $worked = 0
    for ($i=0; $i -lt $Samples.Count -and $worked -lt 3; $i++) { if ($null -eq $Samples[$i]) { break }; $worked++ }
    $Samples.RemoveAt($i)
}

function Get-Health($Samples) { (Get-HealthReport $Samples).health }

function Format-Health($Report) {
    if ($Report.reason -eq 'loss') { return "LOSS: $($Report.failedProbes) of the last $($Report.probeWindow) probes failed" }
    if ($Report.reason -eq 'latency') { return "SLOW: median $($Report.recent) ms, limit $($Report.limit) ms, baseline $($Report.baseline) ms" }
    return 'ok'
}

function Get-TunnelCounters {
    $nic = [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
        Where-Object { $_.OperationalStatus -eq 'Up' -and ($_.Name -like 'Obscura*' -or $_.Description -like 'Obscura*') } |
        Select-Object -First 1
    if ($nic) { $nic.GetIPv4Statistics() }
}

# Obscura answers a status request that names the current version only when something changes. One such request stays
# open while nothing is going on. So the monitor can rest for a few seconds and still see a drop at once.
function Open-StatusWatch([string]$Version) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.','obscuravpn',[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
    try {
        $pipe.Connect(1000)
        $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json @{getStatus=@{knownVersion=$Version}} -Compress))
        $length = [BitConverter]::GetBytes([uint32]$body.Length)
        [Array]::Reverse($length)
        $pipe.Write($length,0,4)
        $pipe.Write($body,0,$body.Length)
        $pipe.Flush()
        return @{pipe=$pipe; version=$Version; clock=[Diagnostics.Stopwatch]::StartNew(); read=$pipe.ReadAsync((New-Object byte[] 4),0,4)}
    } catch { $pipe.Dispose(); throw }
}

# Rests until Obscura reports a change, a Hopscura job starts or the time is up. Returns the request if it is still open.
function Wait-StatusChange($Watch,[string]$Version,[double]$Seconds) {
    if ($Watch -and $Watch.version -cne $Version) { $Watch.pipe.Dispose(); $Watch = $null }
    if (!$Watch) { try { $Watch = Open-StatusWatch $Version } catch { Start-Sleep -Seconds 1; return $null } }
    $run = Join-Path $env:LOCALAPPDATA 'Hopscura\run.json'
    $was = [IO.File]::GetLastWriteTimeUtc($run)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        $answered = try { $Watch.read.Wait(250) } catch { $true }
        if ($answered) {
            $Watch.pipe.Dispose()
            # Never more than once a second, however often Obscura has something to say.
            $left = 1000 - $Watch.clock.ElapsedMilliseconds
            if ($left -gt 0) { Start-Sleep -Milliseconds $left }
            return $null
        }
        if ([IO.File]::GetLastWriteTimeUtc($run) -ne $was) { break }
    }
    return $Watch
}

# True when nothing needs a look every second: no job, no change under way and no automation waiting for a quiet moment.
function Test-Calm($State,[bool]$Job,$Auto,[string]$Kill,[bool]$PortWanted,[datetime]$Now) {
    if (!$State -or !$State.Version -or $State.State -notin 'connected','disconnected') { return $false }
    if ($Job -or $PortWanted -or $Auto.pending -or ($Kill -eq 'ready' -and $State.State -eq 'connected')) { return $false }
    return !($Auto.rotateAt -and $Auto.rotateAt - [DateTimeOffset]::new($Now).ToUnixTimeMilliseconds() -lt 600000)
}

function Invoke-Monitor {
    $watch = $null
    $lastNetworkPoll = [datetime]::MinValue
    $network = ''; $handled = ''; $binding = ''; $blockedReason = ''; $networkError = ''
    $recorded = [datetime]::MinValue
    $options = $null; $accountTry = [datetime]::MinValue; $dnsInfo = $null; $dnsBlock = $null; $dnsStamp = $null; $dnsRead = [datetime]::MinValue
    $interval = 20      # seconds between latency samples
    $samples = [Collections.Generic.List[object]]::new()
    $exitId = $null; $lastMs = $null; $health = 'ok'; $lastLine = ''
    $lastSample = [datetime]::MinValue; $lastSwitch = [datetime]::MinValue
    $auto = New-Automation; $ledger = New-Ledger; $kill = 'off'; $killError = ''; $moved = $null; $noted = @{}
    $port = $null; $portTries = 0; $portSince = [datetime]::MinValue; $inJob = $false; $lanSeen = $true; $wasUp = $null
    $hops = $null; $hopsFor = ''; $hopTries = 0
    if (!$StatusFile) { Write-Host "Watching Obscura. Latency through the tunnel every $interval s. Ctrl+C to stop." -ForegroundColor Cyan }
    while ($true) {
        if ($HeartbeatFile) {
            $beat = Get-Item -LiteralPath $HeartbeatFile -ErrorAction SilentlyContinue
            if (!$beat -or ((Get-Date) - $beat.LastWriteTime).TotalSeconds -gt 20) { try { Save-Ledger $ledger (Get-Date) } catch {}; return }
        }
        $polled = $HeartbeatFile -and ((Get-Date)-$lastNetworkPoll).TotalSeconds -ge 10
        if ($polled) {
            try {
                $recentRoutes = @(Read-RouteSamples 12)
                $recentBenchmarks = @(Read-LocalList 'Benchmarks' | Select-Object -First 10)
                $renamed = @(Get-RenamedProfiles)      # For the keys.
            } catch { $recentRoutes=@(); $recentBenchmarks=@(); $renamed=@() }
            $lastNetworkPoll = Get-Date
            try {
                $seen = Get-NetworkName
                $binding = Get-NetworkBinding $seen @(Read-LocalList 'Networks')
                $networkError = ''
                if (!$seen -or !$binding) { $handled = '' }
                elseif ($seen -ceq $network -and !(Test-BindingHandled $handled $seen $binding)) {
                    if (Request-NetworkProfile $binding) { $handled = "$seen|$binding" }
                }
                # Remember the name of now. Another profile may take the old one later.
                elseif (Test-BindingHandled $handled $seen $binding) { $handled = "$seen|$binding" }
                $network = $seen
            } catch { $networkError = Get-ErrorPlace $_ }
        }
        $err = $null; $errAt = ''
        try { $s = Get-ObscuraState } catch { $s = $null; $err = $_.Exception.Message; $errAt = Get-ErrorPlace $_ }
        if ($s -and $s.State -eq 'connected') {
            if ($HeartbeatFile -or $Monitor -or $Control) {
                $rules = Read-RoutePolicy
                $violation = Get-CountryViolation $s $rules
                if ($rules.strict -and $violation) {
                    # The command task checks each newly requested route itself. Allow it to
                    # replace the previous tunnel before evaluating background drift.
                    $busy = (Get-ScheduledTask -TaskName 'Hopscura' -TaskPath '\' -ErrorAction SilentlyContinue).State -eq 'Running'
                    if (!$busy) {
                        try {
                            $latest = Get-ObscuraState
                            $rules = Read-RoutePolicy
                            if ($latest.State -eq 'connected' -and $rules.strict -and (Get-CountryViolation $latest $rules)) {
                                $blockedReason = $violation
                                Set-ObscuraTunnel $null $false
                                Write-Status 'monitor' @{state='disconnecting'; blocked=$blockedReason; route=$blockedReason}
                                Start-Sleep -Milliseconds 750
                                continue
                            }
                        } catch { $err = $_.Exception.Message; $errAt = Get-ErrorPlace $_ }
                    }
                } elseif (!$violation) { $blockedReason = '' }
            }
            if ($s.Exit.id -ne $exitId -or $lastRelay -ne $s.Relay.id) { $lastRelay=$s.Relay.id; $exitId = $s.Exit.id; $port = $null; $portTries = 10; $samples.Clear(); $lastMs = $null; $health = 'ok'; $lastSample = [datetime]::MinValue }
            if (((Get-Date) - $lastSample).TotalSeconds -ge $interval) {
                $lastSample = Get-Date
                $ms = $null
                $pingOK = $null
                $source = $null
                try { $source = Get-TunnelSource; $t = Read-TunnelSample $source; if ($t) { $ms = [int][math]::Round($t.Ms) } } catch {}
                if ($source) {
                    try {
                        & "$env:SystemRoot\System32\ping.exe" -4 -n 1 -w 1200 -S $source 1.1.1.1 *> $null
                        $pingOK = ($LASTEXITCODE -eq 0)
                    } catch {}
                }
                Add-HealthSample $samples $ms
                $lastMs = $ms
            }
        } else { $exitId = $null; $samples.Clear(); $lastMs = $null; $health = 'ok' }

        # Reading the DNS task takes a moment, so only every 10 s or right after a change.
        try {
            $stamp = (Get-ItemProperty -LiteralPath $StateKey -Name DnsChanged -ErrorAction SilentlyContinue).DnsChanged
            if ($stamp -ne $dnsStamp -or ((Get-Date) - $dnsRead).TotalSeconds -ge 10) {
                $dnsStamp = $stamp; $dnsRead = Get-Date
                $dnsInfo = Get-DnsInfo
                $own = Get-ObscuraStatus
                $dnsBlock = $own.dnsContentBlock
                $options = Get-ObscuraOptions $own
                if ($HeartbeatFile -and $s -and $s.State -eq 'connected' -and (Update-ObscuraAccount $own $accountTry)) { $accountTry = Get-Date }
            }
        } catch {}
        # Worked out every pass, so a changed limit applies at once.
        $limits = Read-SlowLimits
        $quality = Get-HealthReport $samples $limits.percent $limits.extra
        $health = $quality.health
        $data = @{state=$(if ($s) { $s.State } else { 'unknown' }); slowPercent=$limits.percent; slowExtraMs=$limits.extra}
        foreach ($field in $quality.Keys) { $data[$field] = $quality[$field] }
        $jobRunning = $HeartbeatFile -and (Test-JobRunning)
        # A job may reconnect to the same servers on another port. Then only a relay choice made since it started counts.
        $wasIn = $inJob; $inJob = $HeartbeatFile -and (Test-JobRunning -Now)
        if ($inJob) { $portTries = 10; if (!$wasIn) { $portSince = Get-Date } }
        # A connection made elsewhere, or by Obscura itself after a drop. A job closes the old connections itself.
        if ($HeartbeatFile -and $s) {
            $isUp = $s.State -eq 'connected'
            if ($isUp -and $wasUp -eq $false -and !$jobRunning) { Close-OutsideConnection }
            $wasUp = $isUp
        }
        if ($HeartbeatFile) {
            try {
                $vpn = if ($s) { $s.State }
                $kill = Get-KillSwitchState $vpn
                # Also covers a connection made in the official app, and the first one after a restart.
                if ($kill -eq 'ready' -and $vpn -eq 'connected' -and !$jobRunning) { $killError = Use-KillSwitch; $kill = Get-KillSwitchState $vpn }
                if ($kill -in 'on','blocking' -and !(Get-KillSwitch).on) { Clear-KillSwitchFilters; $kill = 'off' }
                if ($kill -ne 'ready') { $killError = '' }
            } catch { $killError = $_.Exception.Message }
        }
        $data.killSwitch=$kill; $data.killError=$killError
        $data.network=$network; $data.networkProfile=$binding; $data.networkError=$networkError
        $data.blocked=$blockedReason
        $data.dns=$dnsInfo; $data.dnsBlock=$dnsBlock; $data.obscura=$options
        $data.routes=$recentRoutes; $data.benchmarks=$recentBenchmarks; $data.renamed=$renamed
        if ($err) {
            $data.text = $err; $data.errorAt = $errAt
            $service = Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue
            if (!$service) { $data.missing = $true }
            elseif ($service.Status -eq 'StartPending') { $data.text = "Obscura's service is starting." }
            elseif ($service.Status -eq 'Stopped' -and $service.StartType -ne 'Disabled') { $data.service = 'stopped'; $data.text = "Its Windows service has stopped. Connect starts it." }
        }
        if ($s -and $s.ConnectError) { $data.connectError = [string]$s.ConnectError }
        if ($exitId) {
            $data.exit = $exitId; $data.server = [string]$s.Exit.provider_id; $data.city = [string]$s.Exit.city_name
            $data.country = ([string]$s.Exit.country_code).ToUpperInvariant(); $data.relay = [string]$s.Relay.id
            $data.relayCity = [string]$s.Relay.city_name
            $data.relayCountry = ([string]$s.Relay.country_code).ToUpperInvariant()
            $data.transport = [string]$s.Transport
            # A few times while something is unknown: the lists may not have been saved yet.
            if ($hopsFor -cne "$($data.relay)>$($data.server)") { $hopsFor = "$($data.relay)>$($data.server)"; $hops = $null; $hopTries = 0 }
            if (!$hops -or ($polled -and $hopTries -lt 6 -and (!$hops.entry -or !$hops.exit))) { $hopTries++; $hops = Get-HopHosts $data.relay $data.server }
            $data.relayHost = $hops.entry; $data.exitHost = $hops.exit
            if ($null -ne $hops.owned) { $data.exitOwned = $hops.owned }
            if ($null -ne $hops.ram) { $data.exitRam = $hops.ram }
            try { $data.route = Get-LiveRoute $s } catch { $data.route = 'Incomplete' }
            $data.sampleAt = ([DateTimeOffset]$lastSample).ToUnixTimeMilliseconds()
            $data.ping = $pingOK
            try {
                $stats = Get-TunnelCounters
                if ($stats) { $data.rx = $stats.BytesReceived; $data.tx = $stats.BytesSent }
            } catch {}
            $data.ms = $lastMs; $data.samples = $samples.Count
            if (($HeartbeatFile -or $Control) -and $lastSample -ne $recorded) {
                try {
                    $recorded = $lastSample
                    Add-RouteSample (New-RouteSample $s (,$lastMs))
                    Add-LedgerSample $ledger $data.server $lastMs (Get-Date)
                } catch { $data.historyError = Get-ErrorPlace $_ }
            }
        }
        # The port is only in Obscura's log, which can be a moment behind. Look a few times after connecting, then stop.
        if ($exitId -and $HeartbeatFile -and !$inJob -and $portTries -gt 0) {
            $portTries--
            if (!$portTries -and !$port) { $portSince = [datetime]::MinValue }
            try { $race = Get-LastRelayRace $portSince; if ($race -and $race.Port -and $race.Chosen -eq $lastRelay) { $port = $race.Port; $portTries = 0; Save-EntryTimings $race } } catch {}
        }
        if ($exitId -and $port) { $data.port = $port }
        if ($polled -and $s -and !$jobRunning) {
            try { Update-WireGuardKey -Idle } catch {}
            # Follows the PC to another network, and clears up after a connection that ended elsewhere.
            $lanOn = Get-LanAccess
            if ($lanOn -or $lanSeen) { try { Sync-LanRoutes ($s.State -eq 'connected'); $lanSeen = $lanOn } catch { $data.lanError = Get-ErrorPlace $_ } }
        }
        if ($HeartbeatFile) {
            $clock = Get-Date
            try {
                Add-Moment $ledger $clock $(if ($s) { $s.State } else { '' }) ([string]$data.server) ($jobRunning -or $blockedReason)
                if (($clock-$ledger.saved).TotalSeconds -ge 60) { Save-Ledger $ledger $clock }
            } catch { $data.historyError = Get-ErrorPlace $_ }
            $bits = $null
            if ($null -ne $data.rx) {
                $total = $data.rx + $data.tx
                if ($moved -and $clock -gt $moved.at -and $total -ge $moved.total) { $bits = 8*($total-$moved.total)/($clock-$moved.at).TotalSeconds }
                $moved = @{at=$clock; total=$total}
            } else { $moved = $null }
            if ($s -and !$jobRunning) {
                try {
                    if ($polled) {
                        Update-Schedule $auto $s $dnsInfo $clock
                        Update-NetworkGuard $auto $network $s '' $clock $binding
                    }
                    Update-AppProfile $auto $s $bits $clock
                    Update-Rotation $auto $s $bits $clock
                } catch { $data.autoError = Get-ErrorPlace $_ }
            } elseif ($polled -and !$jobRunning) {
                try { Update-NetworkGuard $auto $network $null ([string]$data.service) $clock $binding } catch { $data.autoError = Get-ErrorPlace $_ }
            }
            if ($s) { foreach ($event in @(Get-MonitorEvents $noted $s.State ([string]$data.server) ([string]$data.city) $kill $quality $blockedReason $jobRunning)) { Write-Event $event.k $event } }
            $data.rotateAt = $auto.rotateAt
            $data.offer = $auto.offer; $data.autoNote = $auto.note; $data.autoNoteAt = $auto.noteAt
        }
        Write-Status 'monitor' $data
        $line = if (!$s) { "Obscura: $err" } elseif ($exitId) {
            "$($s.State) to $($data.server) ($($data.city)) via $($data.relay) ($($data.relayCountry))  |  $($data.transport)  |  $($data.route)  |  $(if ($null -ne $lastMs) { "$lastMs ms" } else { '- ms' })  |  $(Format-Health $quality)"
        } else { $s.State + $(if ($s.ConnectError) { " (last error: $($s.ConnectError))" } else { '' }) }
        if ($line -ne $lastLine) {
            Write-Host "$(Get-Date -Format 'HH:mm:ss')  $line" -ForegroundColor $(if ($health -eq 'slow') { 'Yellow' } else { 'Gray' })
            $lastLine = $line
        }
        if ($AutoSwitch -and $health -eq 'slow' -and ((Get-Date) - $lastSwitch).TotalMinutes -ge 10) {
            $lastSwitch = Get-Date
            Write-Host "$(Format-Health $quality). Switching to the fastest exit..." -ForegroundColor Yellow
            try { Invoke-RankAndAct ($Where -eq 'Local') '1' } catch { Write-Warning $_.Exception.Message }
        }
        if ($HeartbeatFile -and (Test-Calm $s ($jobRunning -or $inJob) $auto $kill ($exitId -and !$port -and $portTries -gt 0) (Get-Date))) { $watch = Wait-StatusChange $watch $s.Version 3 }
        else {
            if ($watch) { $watch.pipe.Dispose(); $watch = $null }
            Start-Sleep -Seconds 1
        }
    }
}

# ============================================================================================
# Leak check: where traffic and DNS lookups come out, using Mullvad's own check (am.i.mullvad.net)
# ============================================================================================
# none: nothing answers over IPv6. vpn: it leaves through Mullvad. leak: it leaves some other way.
function Get-Ipv6Path {
    if (!(Test-Ipv6Route)) { return 'none' }
    # IPv6 works, so the test site must answer before anything can be said. It sometimes does not at first.
    foreach ($try in 1..3) {
        if ($try -gt 1) { Write-Host 'The IPv6 test did not answer. Trying again...'; Start-Sleep -Seconds 2 }
        Test-Cancel
        $me = Read-Ipv6Address
        if ($me -and $me.ip) { return $(if ($me.mullvad_exit_ip) { 'vpn' } else { 'leak' }) }
    }
    return 'unknown'
}
function Read-Ipv6Address { try { ((& "$env:SystemRoot\System32\curl.exe" -q -6 --silent --fail --noproxy '*' --max-time 8 'https://ipv6.am.i.mullvad.net/json') -join '') | ConvertFrom-Json } catch {} }
function Test-Ipv6Route { $null = & "$env:SystemRoot\System32\curl.exe" -q -6 --silent --fail --noproxy '*' --max-time 5 'https://[2606:4700:4700::1111]/cdn-cgi/trace'; return $LASTEXITCODE -eq 0 }

# The DNS servers the test site saw. It has no page for a test it saw no lookup of, which is so for some exits every time.
function Read-DnsTest([string]$Token) {
    try { Read-Json "https://am.i.mullvad.net/dnsleak/$Token" | Where-Object { $_ } }
    catch { if ($_.Exception.Message -notmatch '\(404\)') { throw } }
}
function Invoke-LeakCheck {
    Write-Host 'Checking where your traffic and DNS lookups come out (am.i.mullvad.net)...'
    $me = Read-Json 'https://am.i.mullvad.net/json'
    $token = -join (1..24 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    # The random hostname is unique. Leave the system DNS cache intact.
    for ($i = 1; $i -le 2; $i++) { try { $null = Resolve-DnsName "$token.dnsleak.am.i.mullvad.net" -Type A -QuickTimeout -ErrorAction Stop } catch {} }
    Start-Sleep -Milliseconds 1000
    $resolvers = @(Read-DnsTest $token)
    $state = if ($Admin -and $ObscuraInstalled) { try { Get-ObscuraState } catch { $null } }
    # DNS servers you chose: the ones in Windows' DNS policy (set by Obscura or by this tool's custom DNS), plus NextDNS
    # when its own test says you are using it.
    $chosen = @(Get-DnsClientNrptPolicy -ErrorAction SilentlyContinue | ForEach-Object { $_.NameServers } | Where-Object { $_ })
    $next = $null
    try { $next = ((& "$env:SystemRoot\System32\curl.exe" -q -s -L -m 10 https://test.nextdns.io) -join '') | ConvertFrom-Json } catch {}
    if ($next -and $next.status -eq 'ok') { $chosen += [string]$next.destIP }
    # Big providers answer from one address and look names up from others. Ask the chosen provider directly and compare.
    $provider = @(Get-DnsProviderServers)
    $providerNames = @($provider | ForEach-Object { [string]$_.organization } | Where-Object { $_ } | Select-Object -Unique)
    $chosen += @($provider | ForEach-Object { [string]$_.ip })
    $custom = Get-DnsTaskConfig
    if ($custom.proxy) { $chosen += @($custom.servers) }       # Windows' policy names dnsproxy on this PC instead

    $exitOk = [bool]$me.mullvad_exit_ip
    $via = if ($exitOk) { "Mullvad exit $($me.mullvad_exit_ip_hostname)" } else { 'not a Mullvad exit' }
    Write-Host "`nTraffic  $($me.ip)  $($me.city), $($me.country)  |  $via" -ForegroundColor $(if ($exitOk) { 'Green' } else { 'Yellow' })
    if (!$resolvers.Count) { Write-Warning 'DNS: no lookup reached the test server, so DNS could not be checked.' }
    $unknown = @()
    foreach ($r in $resolvers) {
        $mine = $r.mullvad_dns -or ([string]$r.ip -in $chosen) -or ([string]$r.organization -and [string]$r.organization -in $providerNames)
        if (!$mine) { $unknown += $r }
        $who = if ($r.mullvad_dns) { "Mullvad DNS $($r.mullvad_dns_hostname)" }
            elseif ($mine) { "your chosen DNS, $($r.organization)" } else { "not Mullvad DNS, $($r.organization)" }
        Write-Host "DNS      $($r.ip)  $($r.city), $($r.country)  |  $who" -ForegroundColor $(if ($mine) { 'Green' } else { 'Yellow' })
    }
    if ($next -and $next.status -eq 'ok') {
        $through = if ([string]$next.client -eq [string]$me.ip) { ', reached through the VPN' } else { '' }
        Write-Host "NextDNS  in use, $($next.protocol)$(if ($next.profile) { ', your profile is applied' })$through"
    }
    $dnsOk = $resolvers.Count -gt 0 -and !$unknown.Count
    $ipv6 = Get-Ipv6Path
    Write-Host "IPv6     $(@{none='no route, so nothing can leak'; vpn='through the VPN'; leak='NOT through the VPN'; unknown='could not be checked'}[$ipv6])" -ForegroundColor $(if ($ipv6 -in 'none','vpn') { 'Green' } else { 'Yellow' })
    if ($state -and $state.State -ne 'connected') { Write-Host 'Obscura is not connected, so traffic goes out directly. That is expected.' }
    elseif (!$exitOk) { Write-Host 'Traffic is NOT going through the VPN.' -ForegroundColor Red }
    elseif ($ipv6 -eq 'leak') { Write-Host 'IPv6 traffic leaves outside the VPN. Turn IPv6 off for your network adapter, or turn on the kill switch.' -ForegroundColor Red }
    elseif ($dnsOk -and $ipv6 -eq 'unknown') { Write-Host 'Traffic and DNS go through the VPN. IPv6 works here but could not be checked, so run the check again.' -ForegroundColor Yellow }
    elseif ($dnsOk) { Write-Host 'No leaks: traffic goes through the VPN, and DNS goes to Mullvad DNS or the DNS you chose.' -ForegroundColor Green }
    elseif ($resolvers.Count -and $custom.provider -eq 'network') { Write-Host 'Traffic goes through the VPN. DNS goes to your own network, outside the VPN, as you chose.' -ForegroundColor Yellow }
    elseif ($resolvers.Count -and $custom -and !$provider.Count) { Write-Host 'Traffic goes through the VPN. The DNS servers seen could not be matched to your custom DNS provider, so check them above.' -ForegroundColor Yellow }
    elseif ($resolvers.Count) { Write-Host "Traffic goes through the VPN, but DNS lookups also reach $(@($unknown | ForEach-Object { $_.ip }) -join ', '), which is neither Mullvad DNS nor DNS you chose. This may be a DNS leak." -ForegroundColor Red }
    if ($StatusFile -and $env:HOPSCURA_DECK_CHECK -eq '1') {
        Write-Status 'leak' @{mullvad=$exitOk; dnsOk=$dnsOk; ipv6=$ipv6; checked=$resolvers.Count; connected=($state.State -eq 'connected'); exit=$state.Exit.id}
        return
    }
    Write-Status 'leak' @{ip=[string]$me.ip; country=[string]$me.country; mullvad=$exitOk; exit=[string]$me.mullvad_exit_ip_hostname
        dns=@($resolvers | ForEach-Object { [string]$_.ip }); dnsOk=$dnsOk; ipv6=$ipv6}
}

# ============================================================================================
# Main
# ============================================================================================
function Show-SessionHistory {
    $file = Join-Path $env:LOCALAPPDATA 'Hopscura\sessions.json'
    if (!(Test-Path -LiteralPath $file)) { Write-Host 'No sessions recorded yet. Start Stream Deck with the Hopscura plugin.'; return }
    $db = [IO.File]::ReadAllText($file) | ConvertFrom-Json
    $now = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    foreach ($r in @($db.active)+@($db.history)) {
        if (!$r) { continue }
        $start = [DateTimeOffset]::FromUnixTimeMilliseconds($r.start).LocalDateTime
        $status = if ($r.end) { $r.reason } elseif ($now-$r.seen -lt 45000) { 'Monitoring' } else { 'Last observed' }
        $until = if ($r.end) { $r.end } else { $r.seen }
        $duration = [TimeSpan]::FromMilliseconds($until-$r.start)
        Write-Host ("{0:dd MMM yyyy HH:mm}  {1}h {2}m  {3}  {4}" -f $start,[math]::Floor($duration.TotalHours),$duration.Minutes,$r.exit,$status) -ForegroundColor Cyan
        Write-Host ("  {0} switches   {1:N1} MB down   {2:N1} MB up" -f $r.switches,($r.rx/1e6),($r.tx/1e6))
        foreach ($e in $r.events) {
            $at = [DateTimeOffset]::FromUnixTimeMilliseconds($e.time).LocalDateTime
            Write-Host ("  {0:HH:mm:ss}  {1}/{2} -> {3}/{4}  {5}" -f $at,$e.oldRelay,$e.from,$e.relay,$e.to,$e.reason)
        }
    }
    foreach ($server in $db.servers.PSObject.Properties) {
        if ($server.Value.until -gt $now) {
            $until = [DateTimeOffset]::FromUnixTimeMilliseconds($server.Value.until).LocalDateTime
            Write-Host ("Skipping {0} until {1:HH:mm}" -f $server.Name,$until) -ForegroundColor Yellow
        }
    }
}
if ($History) { Show-SessionHistory; return }
if ($Disconnect) {
    if (!(Test-Elevated)) { throw "-Disconnect needs Administrator rights." }
    try {
        Write-Status 'disconnecting'
        Invoke-Disconnect
        Write-Host 'Disconnected.' -ForegroundColor Green
        Write-Status 'disconnected'
    } catch { Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
    return
}
if ($KillSwitch) {
    # Before anything that needs Obscura or a connection: turning it off must always work.
    try {
        if (!(Test-Elevated)) { throw 'The kill switch needs administrator rights.' }
        Invoke-KillSwitch $KillSwitch (!$BlockLan)
    } catch { Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
    return
}
Move-LegacyState
if ($Migrate) { Clear-OldLogs; try { Update-DnsTask; Restart-DnsRelay } catch { Write-Warning "Could not update the DNS task: $($_.Exception.Message)" }; return }
if ($Cleanup) {
    if (!$Admin) { throw 'Removing Hopscura needs administrator rights.' }
    Save-KillSwitch $false $true
    Clear-KillSwitchFilters
    Sync-LanRoutes $false
    Remove-CustomDns
    Set-RelayPolicy (New-RelayPolicy '' '')
    Remove-MachineState
    return
}
if ($DnsAction) {
    if (!$Admin) { throw 'Changing DNS needs administrator rights.' }
    try { Invoke-DnsAction $DnsAction $DnsSpec }
    catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
        Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1
    }
    return
}
$Policy = Read-RoutePolicy
if ($ObscuraSetting) {
    if (!$Admin) { throw 'Changing Obscura settings needs administrator rights.' }
    try { Invoke-ObscuraSetting $ObscuraSetting ([bool]$TurnOn) }
    catch { if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }; throw }
    return
}
if ($FirewallAction) {
    if (!$Admin) { throw 'Firewall management needs administrator rights.' }
    if ($FirewallAction -eq 'reset') {
        Set-RelayPolicy (New-RelayPolicy '' '')
        Save-LocalValue 'FirewallReport' '{"blocked":[],"addresses":[],"enabled":false}'
    } else {
        if ($FirewallAction -eq 'refresh') { Set-RelayPolicy $Policy }
        Get-FirewallReport
    }
    $report = (Get-ItemProperty -LiteralPath $SettingsKey -Name FirewallReport).FirewallReport | ConvertFrom-Json
    Write-Status 'firewall' @{text="Firewall: $FirewallAction complete"; enabled=$report.enabled; count=$report.addresses.Count}
    return
}
if ($NewEntry) {
    try {
        if (!(Test-Elevated)) { throw '-NewEntry needs Administrator rights.' }
        Write-Status 'start'; Invoke-NewEntry
    } catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
        Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1
    }
    return
}
$Policy = Read-NextPolicy
$InheritedCountry = ''
if ($Policy.strict -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName -and ($ExitId -or !$StrictCountries)) {
    # An unscoped recovery or direct selection must not silently move the strict pin.
    $InheritedCountry = $Policy.exitCountry
    if ($InheritedCountry -notmatch '^[a-z]{2}$') { throw 'Invalid saved strict country. Restore the defaults under Protection > Firewall.' }
    $StrictCountries = $true
    if ($Policy.split) { $SeparateCountries=$true }
}
if (!$RelayCountries -and !$ExcludeRelays -and !$EntryServer -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName) {
    if ($Policy.split) { $SeparateCountries=$true }
    if ($Policy.strict) { $StrictCountries=$true }
}
if ($RelayCountries -or $ExcludeRelays -or $EntryServer) {
    if ($ClearRelayFilter) { throw 'Cannot clear and set entry server rules together.' }
    $Policy = New-RelayPolicy $RelayCountries $ExcludeRelays $EntryServer
} elseif ($ClearRelayFilter) {
    $Policy = New-RelayPolicy '' ''
    if (!$Where -and !$ExitId -and !$RankOnly) { Set-RelayPolicy $Policy; return }
}
if ($ProfileName) { . Select-RouteProfile $ProfileName }
if ($Daita) { Write-Warning "-Daita no longer filters. DAITA needs Mullvad's own app, so an exit that supports it gives no extra protection through Obscura." }
if ($RamOnly) { Write-Warning "-RamOnly no longer filters. When this version was made, all of Mullvad's servers ran from RAM." }
if ($ExitId) {
    if ($ProfileName -or $BothHops -or $Where) {
        $OriginCode = if ($CountryCode) { (Get-CountryRegion $CountryCode).TwoLetterISORegionName } else { (Get-WindowsCountry).TwoLetterISORegionName }
    }
    if ($BothHops) { . Use-BothHopPolicy }
    if (!(Test-Elevated)) { throw "-ExitId needs Administrator rights." }
    try { Write-Status 'start'; Test-Cancel; Start-ObscuraService; Connect-ExitById $ExitId }
    catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
        Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1
    }
    return
}
Write-Status 'start'
if ($Monitor -and !$AutoSwitch) {
    if (!$Admin) { throw 'Monitoring requires administrator access.' }
    Invoke-Monitor
    return
}
if ($SpeedTest) {
    if (!(Test-Elevated)) { throw '-SpeedTest needs Administrator rights.' }
    try { Invoke-SpeedTest }
    catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
        Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1
    }
    return
}
if ($LeakCheck -and $env:HOPSCURA_DECK_CHECK -eq '1') {
    $Admin = Test-Elevated
    $ObscuraInstalled = $true
    if ((Get-ObscuraState).State -ne 'connected') { throw 'Connect first' }
    try { Invoke-LeakCheck } catch { if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }; throw }
    return
}
if ($CountryCode) {
    $Origin = Get-CountryRegion $CountryCode
    if (!$Origin) { throw 'Unknown country. Use -CountryCode with a two-letter country code, e.g. -CountryCode US.' }
    Write-Host "Home country  $($Origin.EnglishName) ($($Origin.TwoLetterISORegionName))  |  set with -CountryCode" -ForegroundColor Cyan
} else {
    $Origin = Get-WindowsCountry
    $how = 'from Windows region settings'
    if (!$Origin) { throw 'Could not work out your country. Run again with -CountryCode, e.g. -CountryCode US.' }
    Write-Host "Home country  $($Origin.EnglishName) ($($Origin.TwoLetterISORegionName))  |  $how. Use -CountryCode to override." -ForegroundColor Cyan
}
$OriginCode = $Origin.TwoLetterISORegionName
$Admin = Test-Elevated
$country = $Origin.EnglishName
$ObscuraInstalled = [bool](Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue)
$Control = $Admin -and $ObscuraInstalled -and !$RankOnly     # Can connect, test and change settings
if ($Admin -and !$ObscuraInstalled) { Write-Warning 'Obscura VPN is not installed. Ranking works; connecting, testing, DNS and settings need Obscura.' }

if ($StatusFile -and !$RankOnly -and !$ObscuraInstalled) {
    Write-Status 'error' @{text='Obscura VPN is not installed.'}
    Write-Host 'Obscura VPN is not installed.' -ForegroundColor Red
    exit 1
}

function Invoke-RankAndAct([bool]$WantLocal,[string]$Preset) {
    if ($ProfileName -or $BothHops -or !$StrictCountries) { $InheritedCountry = '' }
    if ($CompareRoutes) { $Preset = 'T' }
    if ($Control -and $Preset -and !$SameCity) { Start-ObscuraService }
    if ($SameCity) {
        $before = Get-ObscuraState
        if ($before.State -ne 'connected') { throw 'Connect first. Then Hopscura can move to another server in the same city.' }
        $CityNow = $before.Exit
        # Without a profile, the companies this connection had to avoid still count, and so does allowing only Mullvad's own servers.
        if (!$ProfileName) {
            $made = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
            if ($made -and $made.exit -ceq [string]$before.Exit.id) {
                if (!$HostSet.Count) { $HostSet = ConvertTo-HostSet $made.hosts }
                if ($made.owned -eq $true) { $Filter = $Filter.Clone(); $Filter.Owned = $true }
            }
        }
        # Servers in one city are equally far away, so pings would only cost time.
        $Preset = '1'; $PrivacyMode = $true
    }
    if (!$PrivacyMode -and (Get-KillSwitch).on) {
        $PrivacyMode = $true
        Write-Host 'The kill switch blocks direct pings, so exits are ranked without them.'
    }
    if ($BothHops) {
        . Use-BothHopPolicy
        $WantLocal = $false
    } elseif (!$PrivacyMode -and !$CountryCode -and !$ProfileName) {
        $detected = Get-IpCountry
        if ($detected) {
            $Origin = $detected
            $OriginCode = $detected.TwoLetterISORegionName
            Write-Host "Ranking using physical IP region $OriginCode."
        }
    }
    $result = Get-Ranking $WantLocal
    $best = @($result.Best)
    if (!$Control) {
        if (!$ObscuraInstalled) { Write-Host 'Install Obscura VPN to connect to these exits.' -ForegroundColor Yellow }
        elseif (!$Admin) { Write-Host 'Run as Administrator to connect or test.' -ForegroundColor Yellow }
        return
    }
    $c = if ($Preset) { $Preset } else { Read-Choice "[1-$($best.Count)] Connect to that exit   [T] Test all $($best.Count) through Obscura and connect to the best   [Enter] Back" }
    $c = $c.ToUpperInvariant()
    $script:RelayReady = $false
    if ($c -and !$Preset) { Start-ObscuraService }
    if ($c -match '^[0-9]+$' -and [int]$c -ge 1 -and [int]$c -le $best.Count) { Invoke-ConnectExit $best[[int]$c-1] }
    elseif ($c -eq 'T') { Invoke-ExitTest $best }
}

if ($LeakCheck) {
    try { Invoke-LeakCheck } catch { if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }; Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
    return
}
if ($Monitor) {
    if (!$Control) { throw '-Monitor needs Obscura and Administrator rights.' }
    Invoke-Monitor
    return
}

if ($BothHops -and !$Where) { $Where = 'International'; if (!$Action) { $Action = '1' } }
if ($Where) {
    if ($Where -notin 'Local','International') { throw '-Where must be Local or International.' }
    try { Invoke-RankAndAct ($Where -eq 'Local') $Action }
    catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
        Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1
    }
    return
}

while ($true) {
    $line = if (!$ObscuraInstalled) { 'Obscura: not installed (ranking only)' } else { 'Obscura: needs Administrator to read' }
    $current = $null
    if ($Control) { try { $current = Get-ObscuraState; $line = "Obscura: $(Format-ObscuraState $current)" } catch { $line = "Obscura: $($_.Exception.Message)" } }
    $filters = @()
    if ($Filter.Owned) { $filters += 'Mullvad-owned' }
    if ($Filter.Provider) { $filters += "host $($Filter.Provider)" }
    if ($HostSet.Count) { $filters += "not at $(@($HostSet) -join ', ')" }
    $filters += "max $(if ($Filter.MaxPerCity) { $Filter.MaxPerCity } else { 'unlimited' }) per city"
    Write-Host "`n==================== HOPSCURA ====================" -ForegroundColor Cyan
    Write-Host $line
    if ($Control) {
        if ($current.State -eq 'connected') { Write-Host "Route: $(Get-LiveRoute $current) | $($current.Relay.country_code) -> $($current.Exit.country_code)"
            $hops = Get-HopHosts ([string]$current.Relay.id) ([string]$current.Exit.provider_id)
            if ($hops.entry -and $hops.entry -eq $hops.exit) { Write-Host "$($hops.entry) hosts both servers, so one company could see both ends. Avoid it with [3]." -ForegroundColor Yellow }
            if ($null -ne $hops.owned) { Write-Host "Exit server: $(if ($hops.owned) { 'owned by Mullvad' } else { 'rented by Mullvad' })$(if ($hops.exit) { ", hosted by $($hops.exit)" })$(if ($hops.ram) { ', RAM-only' })" }
        }
        $activePolicy = Read-RoutePolicy
        Write-Host "Entry server rules | allow: $($activePolicy.only) | exclude: $($activePolicy.exclude)$(if ($activePolicy.relay) { " | entry server: $($activePolicy.relay)" })$(if ($activePolicy.skip) { " | skipped for now: $($activePolicy.skip)" })"
        Write-Host '[R] Set entry server rules   [C] Clear them   [S] Save profile   [P] Connect profile'
    }
    Write-Host "[M] Privacy Mode (no direct pings): $([bool]$PrivacyMode)"
    if ($Control) { Write-Host "DNS: $(Format-DnsState)" }
    $rankLabel = if ($PrivacyMode) { 'Privacy Mode shortlist' } else { 'Fastest exits' }
    Write-Host "[1] $rankLabel in $country"
    Write-Host "[2] $rankLabel outside $country"
    Write-Host "[3] Server filters: $($filters -join ', ')"
    if ($Control) {
        Write-Host '[4] DNS: Control D, NextDNS, Quad9 and others, custom, pause'
        Write-Host '[5] Obscura settings: content blocking, experimental features'
        Write-Host '[6] Connect / disconnect'
        if ($current.State -eq 'connected') { Write-Host "[Y] Another server in $($current.Exit.city_name)" }
    }
    if ($Control) {
        Write-Host "[A] Connect both hops outside $country   [X] Connect excluding countries on both hops"
        Write-Host '    Replaces the entry server rules. C clears them.'
    }
    Write-Host "[D] Different countries: $([bool]$SeparateCountries)   [E] Strict mode (disconnect on a wrong country): $([bool]$StrictCountries)"
    Write-Host '[B] Benchmark top three and connect   [H] Route history   [N] Network profiles   [F] Firewall'
    Write-Host '[7] Leak check: do traffic and DNS go through the VPN?'
    if ($Control) { Write-Host '[8] Watch the connection: latency through the tunnel every 20 s, Ctrl+C to stop' }
    if ($Control) { Write-Host "[K] Kill switch: $(try { Get-KillSwitchState $current.State } catch { 'unknown' })" }
    Write-Host '[9] Stream Deck session history and temporary exclusions'
    $c = (Read-Choice '[Q] Quit').ToUpperInvariant()
    try {
        switch ($c) {
            { $_ -in 'A','X' } { if ($Control) {
                try {
                    $BothHops = if ($c -eq 'A') { 'Abroad' } else { 'Exclude' }
                    $AvoidCountries = if ($c -eq 'X') { Read-Choice 'Exclude from both hops (e.g. GB,US)' } else { '' }
                    Invoke-RankAndAct $false '1'
                } finally {
                    $BothHops = ''; $AvoidCountries = ''; $script:RelayReady = $false
                    $Policy = Read-NextPolicy
                }
            } }
            'D' { $SeparateCountries = !$SeparateCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter=$true }
            'E' { $StrictCountries = !$StrictCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter=$true }
            'Y' { if ($Control) { try { $SameCity=$true; Invoke-RankAndAct $false '1' } finally { $SameCity=$false } } }
            'B' { if ($Control) { try { $CompareRoutes=$true; Invoke-RankAndAct $false 'T' } finally { $CompareRoutes=$false } } }
            'H' { foreach ($kind in 'Benchmarks','RouteSamples') {
                Write-Host $kind
                $(if ($kind -eq 'Benchmarks') { Read-LocalList $kind | Select-Object -First 20 } else { Read-RouteSamples 20 }) | Format-Table @{n='When';e={[DateTimeOffset]::FromUnixTimeMilliseconds($_.time).LocalDateTime}},relay,entry,exit,country,ms,jitter,failed,attempts -AutoSize | Out-Host
            } }
            'N' { Show-NetworkProfiles }
            'F' { if ($Control) { if ((Read-Choice 'Refresh blocked IPs first? [Y/N]') -eq 'Y') { Set-RelayPolicy (Read-RoutePolicy) }; Get-FirewallReport } }
            'M' { $PrivacyMode = !$PrivacyMode }
            'R' { if ($Control) {
                $next = New-RelayPolicy (Read-Choice 'Allow only entry servers in these countries (DE,NL or blank)') (Read-Choice 'Never enter through these countries (GB,US or blank)') (Read-Choice 'Only this entry server (e.g. BRU-001, or blank)')
                if (!$next.only -and !$next.exclude -and !$next.relay) { throw 'Use C to clear the rules.' }
                Set-RelayPolicy $next
                $Policy = $next
                $script:RelayReady = $false
            } }
            'C' { if ($Control) {
                $next = New-RelayPolicy '' ''
                Set-RelayPolicy $next
                $Policy = $next; $SeparateCountries=$false; $StrictCountries=$false
                $script:RelayReady = $false
            } }
            'S' { if ($Control) { Save-RouteProfile } }
            'P' { if ($Control) {
                if (!(Test-Path $ProfileKey)) { throw 'Save a profile with S first.' }
                Write-Host "Profiles: $((Get-Item $ProfileKey).GetValueNames() -join ', ')"
                $name = Read-Choice 'Connect profile (replaces the entry server rules)'
                if ($name) {
                    $priorPrivacy = $PrivacyMode; $priorSplit=$SeparateCountries; $priorStrict=$StrictCountries; $priorFilter=$Filter
                    try {
                        . Select-RouteProfile $name
                        Invoke-RankAndAct ($Where -eq 'Local') $Action
                    } finally {
                        $ProfileName = ''; $ProfileDns = $null; $ClearRelayFilter = $false; $script:RelayReady = $false
                        $BothHops = ''; $AvoidCountries = ''; $EntryServer = ''
                        $PrivacyMode = $priorPrivacy; $SeparateCountries=$priorSplit; $StrictCountries=$priorStrict; $Filter=$priorFilter
                        $Policy = Read-NextPolicy
                        $IncludeSet = ConvertTo-CountrySet $ExitCountries 'Exits'
                        $ExcludeSet = ConvertTo-CountrySet $ExcludeCountries 'Excluded exits'
                        $HostSet = ConvertTo-HostSet $ExcludeProvider
                    }
                }
            } }
            '1' { Invoke-RankAndAct $true '' }
            '2' { Invoke-RankAndAct $false '' }
            '3' {
                Write-Host '[1] Mullvad-owned servers only   [2] Hosting company   [3] Max per city   [4] Clear all'
                $f = Read-Choice 'Choose'
                switch ($f) {
                    '1' { $Filter.Owned = !$Filter.Owned }
                    '2' {
                        Write-Host "Mullvad's hosting companies: $($HostNames -join ', ')"
                        $keep = Read-Choice 'Only these, e.g. M247,xtom (Enter for any)'
                        $never = Read-Choice 'Never these, e.g. DataPacket (Enter for none)'
                        $null = ConvertTo-HostSet $keep; $HostSet = ConvertTo-HostSet $never
                        $Filter.Provider = $keep; $ExcludeProvider = $never
                    }
                    '3' { $v = Read-Choice 'Max exits per city (0 = no limit)'; if ($v -match '^[0-9]+$') { $Filter.MaxPerCity = [int]$v } }
                    '4' { $Filter.Owned = $false; $Filter.Provider = ''; $Filter.MaxPerCity = 2; $ExcludeProvider = ''; $HostSet = ConvertTo-HostSet '' }
                }
            }
            '4' { if ($Control) { Show-DnsMenu } }
            '5' { if ($Control) { Show-SettingsMenu } }
            '6' {
                if ($Control) {
                    Start-ObscuraService
                    $s = Get-ObscuraState
                    if ($s.State -eq 'disconnected') {
                        Set-ObscuraTunnel $s.LastExit $true
                        $now = Wait-ObscuraConnected $null
                        $null = Complete-Connection $now.Exit.id
                        Write-Host "Connected: $(Format-ObscuraState $now)" -ForegroundColor Green
                    } else { Invoke-Disconnect; Write-Host 'Disconnected.' -ForegroundColor Green }
                }
            }
            '7' { Invoke-LeakCheck }
            'K' { if ($Control) {
                if ((Get-KillSwitch).on) { Invoke-KillSwitch 'off' }
                else { Invoke-KillSwitch 'on' ((Read-Choice 'Keep printers and other devices on your network working? [Y/N]') -ne 'N') }
            } }
            '9' { Show-SessionHistory }
            '8' { if ($Control) { try { Invoke-Monitor } catch [Management.Automation.PipelineStoppedException] {} } }
            'Q' { return }
        }
    } catch { Write-Warning $_.Exception.Message }
}
