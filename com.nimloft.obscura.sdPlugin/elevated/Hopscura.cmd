<# :
@echo off
rem ===== Hopscura: one self-contained file. Double-click to run, from any folder. =====
rem The batch lines below start PowerShell and hand it the rest of this same file.
setlocal
set "HOPSCURA_CMD=%~f0"
powershell.exe -NoProfile -Command "& ([ScriptBlock]::Create([IO.File]::ReadAllText($env:HOPSCURA_CMD))) %*"
if "%errorlevel%"=="99" exit /b 0
if not defined HOPSCURA_NOPAUSE (echo. & pause)
exit /b
#>
# Hopscura: fastest relay, Top 5 Mullvad exits, exit testing, custom DNS and settings.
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
    [switch]$OwnedOnly, [switch]$RamOnly, [switch]$Daita, [string]$Provider = '',
    [ValidateSet('','Abroad','Exclude')][string]$BothHops, [string]$AvoidCountries = '',
    [switch]$SeparateCountries, [switch]$StrictCountries, [switch]$CompareRoutes,
    [ValidateSet('inspect','refresh','reset')][string]$FirewallAction,
    [switch]$PrivacyMode, [string]$ProfileName = '',
    [string]$RelayCountries = '', [string]$ExcludeRelays = '', [switch]$ClearRelayFilter,
    [switch]$History,                            # Show local sessions without requesting elevation
    [switch]$Learned,                            # Apply Stream Deck history and temporary exclusions
    [switch]$NewExit,                            # Prefer exits not used in the last 30 minutes
    [switch]$RankOnly,                           # Rank without Administrator rights. No connecting.
    [string]$ExitCountries = '',                 # Only exits in these countries, e.g. 'DE,NL'. Overrides Local/International
    [string]$ExcludeCountries = '',              # Never exits in these countries, e.g. 'US,GB'
    [string]$ExitId = '',                        # Connect straight to this Obscura exit id, e.g. mullvad-nl-ams-wg-005
    [switch]$Disconnect,                         # Disconnect Obscura and exit
    [switch]$Monitor,                            # Watch the connection: state and latency through the tunnel
    [switch]$AutoSwitch,                         # With -Monitor: switch to the fastest exit when the connection gets slow
    [switch]$LeakCheck,                          # Check that traffic and DNS go through the VPN, then exit
    [string]$StatusFile = '',                    # Write progress as JSON to this file (used by the Stream Deck plugin)
    [string]$ResultFile = '',                    # Write the ranked exits as JSON to this file
    [string]$CancelFile = '',                    # Stop early, restoring the previous connection, when this file appears
    [string]$HeartbeatFile = '',                 # With -Monitor: stop when this file is not touched for 20 s
    [switch]$Migrate                             # Move settings saved under the old name, then exit (used by setup)
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$ObscuraApi = 'https://v1.api.prod.obscura.net/api'
$MullvadApi = 'https://api.mullvad.net/app/v1/relays'
$NrptKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\{fb157da8-6578-4f53-81ea-0a9168e96c1f}'
$DnsTaskName = 'Obscura Custom DNS'
$SettingsKey = 'HKCU:\Software\Hopscura'
$CatalogDir = Join-Path $env:LOCALAPPDATA 'Hopscura\catalog'   # Last server lists, for when the tunnel stops working
$StateKey = 'HKLM:\SOFTWARE\Hopscura'         # Written by the SYSTEM DNS task
$LegacyName = 'ObscuraTool'                  # Earlier name. Only used to move existing settings
$ServiceLog = Join-Path $env:windir 'System32\config\systemprofile\AppData\Local\Obscura\logs\rust-log.ndjson'
$Filter = @{Owned=[bool]$OwnedOnly; RamOnly=[bool]$RamOnly; Daita=[bool]$Daita; Provider=$Provider; MaxPerCity=$MaxPerCity}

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
            Start-Process -FilePath $env:ComSpec -Verb RunAs -ArgumentList "/c `"`"$env:HOPSCURA_CMD`" $argLine`""
        } else {
            Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList "-NoProfile -NoExit -File `"$PSCommandPath`" $argLine"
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
# Progress for other programs (the Stream Deck plugin). Does nothing without -StatusFile.
function Write-Status([string]$Stage,[hashtable]$Data = @{}) {
    if (!$StatusFile) { return }
    if ($env:HOPSCURA_DESKTOP -eq '1') { $Data.origin = 'desktop' }
    $Data.stage = $Stage
    $Data.time = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    try { [IO.File]::WriteAllText($StatusFile,(ConvertTo-Json $Data -Compress)) } catch {}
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

# Saved profiles are data only. The elevated task never accepts program paths or IPs.
$RuleName = 'Nimloft.Hopscura.RelayBlock'
$RuleProgram = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Obscura VPN\obscura.exe'
$ProfileKey = "$SettingsKey\Profiles"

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

function Test-RelayCountry($Policy,[string]$Code) {
    $Code = $Code.ToUpperInvariant()
    return ($Code -match '^[A-Z]{2}$' -and (!$Policy.only -or $Code -in ($Policy.only -split ',')) -and
        $Code -notin ($Policy.exclude -split ','))
}

function New-RelayPolicy([string]$Only,[string]$Exclude) {
    $allowed = ConvertTo-CountrySet $Only 'Relay countries'
    $denied = ConvertTo-CountrySet $Exclude 'Excluded relays'
    foreach ($code in @($allowed) + @($denied)) {
        if (!(Get-CountryRegion $code)) { throw "Unknown relay country: $code" }
        if ($allowed.Contains($code) -and $denied.Contains($code)) { throw "Conflicting relay country: $code" }
    }
    return @{only=($allowed -join ','); exclude=($denied -join ',')}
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
    $Policy = New-RelayPolicy '' ($codes -join ',')
    $IncludeSet = ConvertTo-CountrySet '' 'Exits'
    $ExcludeSet = $codes
    $ClearRelayFilter = $false
    Write-Host "Both hops exclude $($Policy.exclude). Connecting replaces the persistent relay filter."
}

# The country used for separation changes with each exit. Keep the user's base
# lists so a later switch does not accumulate stale exclusions.
function Get-BasePolicy($ActivePolicy) {
    if ($ActivePolicy.split) { return New-RelayPolicy $ActivePolicy.baseOnly $ActivePolicy.baseExclude }
    return New-RelayPolicy $ActivePolicy.only $ActivePolicy.exclude
}

function New-ConnectionPolicy($Base,[string]$Country,[bool]$Split,[bool]$Enforce) {
    if ($Country -notmatch '^[a-z]{2}$') { throw 'Missing exit country.' }
    $Country = $Country.ToUpperInvariant()
    $next = New-RelayPolicy $Base.only $Base.exclude
    if ($Split) {
        $allowed = @($next.only -split ',' | Where-Object { $_ -and $_ -ne $Country })
        if ($next.only -and !$allowed.Count) { throw "No allowed first hop outside $Country." }
        $next = New-RelayPolicy ($allowed -join ',') "$($Base.exclude),$Country"
        $next.baseOnly = [string]$Base.only
        $next.baseExclude = [string]$Base.exclude
    }
    $next.split = $Split
    $next.strict = $Enforce
    $next.exitCountry = $Country
    return $next
}

function Get-CountryViolation($State,$Rules) {
    if (!(Test-RelayCountry $Rules $State.Relay.country_code)) { return 'Relay mismatch' }
    if ($Rules.split -and (!$State.Exit.country_code -or $State.Relay.country_code -eq $State.Exit.country_code)) { return 'Same country' }
    if ($Rules.strict -and $Rules.exitCountry -ne $State.Exit.country_code) { return 'Exit country mismatch' }
}

function Get-FirewallReport {
    $effective = Read-RoutePolicy
    $rule = Get-NetFirewallRule -Name $RuleName -PolicyStore ActiveStore -ErrorAction SilentlyContinue
    $addresses = @()
    if ($rule) { $addresses = @(($rule | Get-NetFirewallAddressFilter).RemoteAddress) }
    $blocked = @(foreach ($r in @(Read-Json "$ObscuraApi/relays")) {
        if ($r.ip_v4 -in $addresses -or !(Test-RelayCountry $effective $r.country_code)) {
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

function Add-RouteSample($Name,$Sample) {
    $limit = if ($Name -eq 'RouteSamples') { 720 } else { 100 }
    $all = @($Sample) + @(Read-LocalList $Name | Select-Object -First ($limit-1))
    Save-LocalValue $Name (ConvertTo-Json -InputObject $all -Compress -Depth 4)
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

function Request-NetworkProfile($Name) {
    $dir = Join-Path $env:LOCALAPPDATA 'Hopscura'
    if ((Get-ScheduledTask -TaskName 'Hopscura' -TaskPath '\').State -ne 'Ready') { return $false }
    $path = Join-Path $dir 'request.json'
    $job = @{action='connect';profile=$Name;origin='network'} | ConvertTo-Json -Compress
    # A request nobody picked up would block every later one.
    if ([IO.File]::Exists($path) -and [math]::Abs(([datetime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($path)).TotalSeconds) -gt 20) { [IO.File]::Delete($path) }
    try { $stream = [IO.File]::Open($path,'CreateNew','Write','None') } catch { return $false }
    try { $bytes=[Text.Encoding]::UTF8.GetBytes($job); $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    Start-ScheduledTask -TaskName 'Hopscura' -TaskPath '\'
    return $true
}

function Show-NetworkProfiles {
    $network = Get-NetworkName
    if (!$network) { throw 'No physical network detected.' }
    $items = @(Read-LocalList 'Networks')
    $items | Format-Table network,profile -AutoSize | Out-Host
    $name = Read-Choice "On joining '$network', connect profile (blank to forget)"
    if ($name) { & { . Select-RouteProfile $name } }
    $updated = @($items | Where-Object network -CNE $network)
    if ($name) { $updated += @{network=$network;profile=$name} }
    Save-LocalValue 'Networks' (ConvertTo-Json -InputObject $updated -Compress)
}

function Get-RelayBlocks($Policy,$List) {
    $allowed = @{}
    $blocked = @{}
    foreach ($r in $List) {
        $ip = [string]$r.ip_v4
        if (!(Test-PublicAddress $ip) -or $r.country_code -notmatch '^[a-z]{2}$') { throw 'Invalid relay catalog. Firewall unchanged.' }
        if (Test-RelayCountry $Policy $r.country_code) { $allowed[$ip]=$true }
        else { $blocked[$ip]=$true }
    }
    if (!$allowed.Count) { throw 'No permitted first hop. Firewall unchanged.' }
    foreach ($ip in $blocked.Keys) {
        if ($allowed.ContainsKey($ip)) { throw 'Conflicting relay locations. Firewall unchanged.' }
        $ip
    }
}

function Set-RelayRule([string[]]$Addresses) {
    $old = Get-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if ($old -and ($old.DisplayName -ne 'Hopscura - blocked relays' -or
        ($old | Get-NetFirewallApplicationFilter).Program -ne $RuleProgram)) { throw 'Unexpected firewall rule owner.' }
    if (!$Addresses.Count) {
        if ($old) { Remove-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction Stop }
        if (Get-NetFirewallRule -Name $RuleName -PolicyStore ActiveStore -ErrorAction SilentlyContinue) { throw 'Relay block still active.' }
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
        (Compare-Object $Addresses $ips)) { throw 'Could not verify the active relay block.' }
}

function Set-RelayPolicy($Policy) {
    $blocks = @()
    if ($Policy.only -or $Policy.exclude) {
        $blocks = @(Get-RelayBlocks $Policy @(Read-Json "$ObscuraApi/relays"))
        Test-Cancel
    }
    if (!(Test-Path $StateKey)) { $null = New-Item -Path $StateKey -Force }
    $priorRule = Get-NetFirewallRule -Name $RuleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    $priorIPs = @()
    if ($priorRule) {
        $priorIPs = @(($priorRule | Get-NetFirewallAddressFilter).RemoteAddress)
        if (!$priorIPs.Count -or 'Any' -in $priorIPs) { throw 'Unexpected relay rule scope.' }
    }
    try {
        Set-RelayRule $blocks
        Set-ItemProperty -LiteralPath $StateKey -Name RelayPolicy -Value (ConvertTo-Json $Policy -Compress)
    } catch {
        try { Set-RelayRule $priorIPs } catch { Write-Warning "Firewall rollback failed: $_" }
        throw
    }
    Write-Host "Obscura firewall: $($blocks.Count) blocked relay IPs. Persists until changed or cleared."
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
    if ($Policy.only -or $Policy.exclude -or $ClearRelayFilter) { Set-RelayPolicy $Policy }
    $script:RelayReady = $true
}

function Save-RouteProfile {
    $name = Read-Choice 'Profile name (letters, digits, underscore or dash)'
    if ($name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid name.' }
    if (((Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue).$name) -and
        (Read-Choice 'Overwrite this profile? [Y/N]') -ne 'Y') { return }
    $mode = Read-Choice 'Exit selection: Local, International, Countries, Abroad (both hops) or Exclude (both hops)'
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
        $relay = New-RelayPolicy (Read-Choice 'Allow only relay countries (blank for any)') (Read-Choice 'Exclude relay countries (optional)')
    }
    $privateRank = (Read-Choice 'Privacy Mode: skip direct ranking probes? [Y/N]') -eq 'Y'
    $test = (Read-Choice 'Test shortlisted exits through the tunnel before choosing? [Y/N]') -eq 'Y'
    $split = (Read-Choice 'Require different countries on each hop? [Y/N]') -eq 'Y'
    $strict = (Read-Choice 'Disconnect on country changes while monitoring? [Y/N]') -eq 'Y'
    $profile = @{separate=$split;strict=$strict;where=$mode; countries=$only; exclude=$exclude; relay=$relay; privacy=$privateRank; test=$test}
    if (!(Test-Path $ProfileKey)) { $null = New-Item -Path $ProfileKey -Force }
    Set-ItemProperty -LiteralPath $ProfileKey -Name $name -Value (ConvertTo-Json $profile -Compress)
    Write-Host "Saved $name. Applying a profile replaces the persistent Obscura relay filter."
}

function Select-RouteProfile([string]$Name) {
    if ($Name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid profile name.' }
    $raw = (Get-ItemProperty -LiteralPath $ProfileKey -Name $Name -ErrorAction SilentlyContinue).$Name
    if (!$raw) { throw "Unknown profile: $Name" }
    $p = $raw | ConvertFrom-Json
    if ($p.where -notin 'Local','International','Countries','Abroad','Exclude' -or $p.privacy -isnot [bool] -or $p.test -isnot [bool] -or
        $null -eq $p.relay.only -or $null -eq $p.relay.exclude) { throw 'Invalid profile data.' }
    $allow = ConvertTo-CountrySet $p.countries 'Exits'
    $deny = ConvertTo-CountrySet $p.exclude 'Excluded exits'
    if ($p.where -eq 'Countries' -and !$allow.Count) { throw 'Profile needs exit countries.' }
    $BothHops = if ($p.where -in 'Abroad','Exclude') { $p.where } else { '' }
    $AvoidCountries = $p.exclude
    $Policy = New-RelayPolicy $p.relay.only $p.relay.exclude
    $ClearRelayFilter = !$Policy.only -and !$Policy.exclude
    $script:RelayReady = $false
    $IncludeSet = $allow
    $ExcludeSet = $deny
    $SeparateCountries = $p.separate -eq $true
    $StrictCountries = $p.strict -eq $true
    $PrivacyMode = $p.privacy
    $Where = if ($p.where -eq 'Local') { 'Local' } else { 'International' }
    $Action = if ($p.test) { 'T' } else { '1' }
    $ProfileName = $Name
}

function Read-Json($Url) {
    $last = if ($HaveCatalogCopy) { 1 } else { 3 }
    $wait = if ($HaveCatalogCopy) { 12 } else { 35 }
    for ($attempt=1; $attempt -le $last; $attempt++) {
        try {
            $response = Invoke-WebRequest -UseBasicParsing -Uri $Url -TimeoutSec $wait
            $script:JsonText = [Text.Encoding]::UTF8.GetString($response.RawContentStream.ToArray())
            return ($script:JsonText | ConvertFrom-Json)
        } catch {
            if ($attempt -eq $last) { throw "Cannot read $Url - $($_.Exception.Message)" }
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
                try { $null = [IO.Directory]::CreateDirectory($CatalogDir); [IO.File]::WriteAllText($file,$script:JsonText) } catch {}
            }
            return $live
        } catch { if (!$HaveCatalogCopy) { throw }; $script:CatalogOffline = $true }
        Write-Warning 'The server lists cannot be read now. Using the last saved copy.'
    }
    return ([IO.File]::ReadAllText($file) | ConvertFrom-Json)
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
if (-not ('ObscuraIcmp' -as [type])) {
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
            $best = [pscustomobject]@{IP=$ip.IPAddress; Name=$adapter.Name; Index=$route.ifIndex; Metric=$metric}
        }
    }
    return $best
}

# ============================================================================================
# Obscura service (pipe). Needs Administrator. The status reply holds the account number: never print it raw.
# ============================================================================================
function Read-PipeBytes($Pipe,[int]$Count) {
    $buffer = New-Object byte[] $Count
    $done = 0
    while ($done -lt $Count) {
        $read = $Pipe.Read($buffer,$done,$Count-$done)
        if ($read -le 0) { throw 'The Obscura service closed the connection.' }
        $done += $read
    }
    return ,$buffer
}

function Invoke-ObscuraService($Command) {
    $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Command -Compress -Depth 12))
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.','obscuravpn',[IO.Pipes.PipeDirection]::InOut)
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
        $head = Read-PipeBytes $pipe 4
        [Array]::Reverse($head)
        $size = [BitConverter]::ToUInt32($head,0)
        if ($size -gt 10000000) { throw 'The Obscura service reply was too large.' }
        $reply = [Text.Encoding]::UTF8.GetString((Read-PipeBytes $pipe $size)) | ConvertFrom-Json
    } finally { $pipe.Dispose() }
    $names = @($reply.PSObject.Properties.Name)
    if ($names -contains 'Err') { throw "The Obscura service returned an error: $($reply.Err)" }
    if ($names -notcontains 'Ok') { throw 'Unexpected reply from the Obscura service. The app may have been updated.' }
    return $reply.Ok
}

function Get-ObscuraStatus { Invoke-ObscuraService @{getStatus=@{knownVersion=$null}} }

function Get-ObscuraState($Status) {
    if (!$Status) { $Status = Get-ObscuraStatus }
    $vpn = $Status.vpnStatus
    $state = @($vpn.PSObject.Properties.Name)[0]
    if ($state -notin 'connected','connecting','disconnected') { throw 'Unexpected status from the Obscura service. The app may have been updated.' }
    $detail = $vpn.$state
    [pscustomobject]@{State=$state; Relay=$detail.relay; Exit=$detail.exit; Transport=$detail.transport
        ConnectError=$detail.connectError; TunnelArgs=$detail.tunnelArgs; LastExit=$Status.lastExit}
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
    $matchesById = @((Read-Json "$ObscuraApi/exits2").exits | Where-Object { $_.id -ceq $Id })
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
    if ($Active) { Initialize-RelayFilter }
    $tunnel = if ($Selector) { @{exit=$Selector} } else { $null }
    $null = Invoke-ObscuraService @{setTunnelArgs=@{args=$tunnel; active=$Active}}
    if (!(Test-Path $StateKey)) { $null = New-Item -Path $StateKey -Force }
    Set-ItemProperty -LiteralPath $StateKey -Name ExpectedExit -Value $(if ($Active) { [string]$Selector.exit.id } else { '' })
}

function Wait-ObscuraConnected([string]$ExitId,[int]$Seconds=45) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lastError = $null
    do {
        Start-Sleep -Milliseconds 500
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
            if (($Policy.only -or $Policy.exclude) -and !(Test-RelayCountry $Policy $now.Relay.country_code)) {
                Set-ObscuraTunnel $null $false
                throw 'Obscura chose an unapproved or unknown first hop. Disconnect requested.'
            }
            return $now
        }
        if ($now.ConnectError) { $lastError = $now.ConnectError }
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    $target = if ($ExitId) { " to $ExitId" } else { '' }
    throw "Obscura did not connect$target within $Seconds s.$(if ($lastError) { " Last error: $lastError." })"
}

function Wait-ObscuraDisconnected([int]$Seconds=20) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 400
        if ((Get-ObscuraState).State -eq 'disconnected') { return }
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    throw "Obscura did not disconnect within $Seconds s."
}

# Same command the app sends when you press Connect, but with one specific exit server.
function Connect-ObscuraExit([string]$ExitId,[string]$ExitCountry) {
    # Check before updating the machine policy or interrupting a working tunnel.
    if ($StrictCountries) { Assert-StrictExit $ExitId $ExitCountry }
    if ($SeparateCountries -or $StrictCountries) {
        $Policy = New-ConnectionPolicy (Get-BasePolicy $Policy) $ExitCountry $SeparateCountries $StrictCountries
        Set-RelayPolicy $Policy
        $script:RelayReady = $true
    }
    if ($BothHops -or $SeparateCountries -or $StrictCountries) {
        Initialize-RelayFilter
        $before = Get-ObscuraState
        # Asking Obscura for the current exit can leave its old first hop in place.
        if ($before.State -eq 'connected' -and ($before.Exit.id -eq $ExitId -or !(Test-RelayCountry $Policy $before.Relay.country_code))) {
            Set-ObscuraTunnel $null $false
            Wait-ObscuraDisconnected
        }
    }
    Set-ObscuraTunnel @{exit=@{id=$ExitId}} $true -RankedExit
    Wait-ObscuraConnected $ExitId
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
            Set-ObscuraTunnel $Saved.Selector $true
            $s = Wait-ObscuraConnected $null
            Write-Host "Restored: $(Format-ObscuraState $s)" -ForegroundColor Green
        } else {
            Set-ObscuraTunnel $null $false
            Write-Host 'Restored: disconnected, as before.' -ForegroundColor Green
        }
    } catch { Write-Warning "Could not restore the previous connection: $($_.Exception.Message) Check Obscura." }
}

function Invoke-ObscuraReconnect {
    $saved = Save-ObscuraTunnel
    if (!$saved.Active) { Write-Host 'Obscura is disconnected. Changes apply on the next connect.'; return }
    Write-Host 'Reconnecting Obscura...'
    $currentRules = Read-RoutePolicy
    if ($currentRules.strict) { Assert-StrictExit $saved.Selector.exit.id $currentRules.exitCountry }
    Set-ObscuraTunnel $null $false
    Wait-ObscuraDisconnected
    Set-ObscuraTunnel $saved.Selector $true
    $s = Wait-ObscuraConnected $null
    Write-Host "Reconnected: $(Format-ObscuraState $s)" -ForegroundColor Green
}

# ============================================================================================
# Obscura's own relay measurements, from the service log
# ============================================================================================
# Each connect, the service races every relay and logs "relay X port P min rtt is Nms", then "selected relay".
function Get-LastRelayRace([datetime]$Since = [datetime]::MinValue) {
    if (!(Test-Path -LiteralPath $ServiceLog)) { return }
    try {
        $stream = [IO.FileStream]::new($ServiceLog,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]'ReadWrite,Delete')
        try { $text = [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() }
    } catch { return }
    $lines = $text -split "`n"
    for ($i = $lines.Count-1; $i -ge 0; $i--) {
        if ($lines[$i] -notmatch '"message_id":"Xdbn2PYb"') { continue }
        $time = [datetime]::MinValue
        if ($lines[$i] -match '"timestamp":"([^"]+)"') { $time = [datetime]::Parse($Matches[1],[Globalization.CultureInfo]::InvariantCulture).ToLocalTime() }
        if ($time -lt $Since) { return }
        $chosen = if ($lines[$i] -match '"relay\.id":"([^"]+)"') { $Matches[1] }
        $rtt = @{}
        for ($j = $i-1; $j -ge 0; $j--) {
            if ($lines[$j] -match '"message_id":"eech6Ier"') { break }
            if ($lines[$j] -match 'relay (\S+) port \d+ min rtt is (\d+)ms') {
                $id = $Matches[1]; $ms = [int]$Matches[2]
                if (!$rtt.ContainsKey($id) -or $ms -lt $rtt[$id]) { $rtt[$id] = $ms }
            }
        }
        $list = @($rtt.GetEnumerator() | Sort-Object Value,Name | ForEach-Object { [pscustomobject]@{Relay=$_.Name; Ms=$_.Value} })
        return [pscustomobject]@{Chosen=$chosen; Time=$time; Relays=$list}
    }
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

# Download from Cloudflare's speed test through the tunnel. Returns Mbps.
function Read-TunnelSpeed([string]$Source,[int]$MB) {
    $bytes = [int64]$MB * 1000000
    $out = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 5 --max-time 40 -o NUL --write-out '%{speed_download}' "https://speed.cloudflare.com/__down?bytes=$bytes"
    if ($LASTEXITCODE -ne 0 -or !$out) { return }
    return [math]::Round([double]::Parse(([string]$out).Trim(),[Globalization.CultureInfo]::InvariantCulture)*8/1e6,0)
}

# ============================================================================================
# Ranking
# ============================================================================================
# Skips exits that were slow in the last 30 minutes, unless that would leave none.
function Get-LearnedOrder($Rows,$Servers,[long]$Now) {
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
        $row | Add-Member -NotePropertyName Score -NotePropertyValue $score -PassThru -Force
    }
}

# "Find a new exit": leave out the current exit and those measured in the last 30 minutes, as long as something is left.
function Select-NewExit($Exits) {
    $current = if ($Control) { try { [string](Get-ObscuraState).Exit.provider_id } catch {} }
    $since = [DateTimeOffset]::Now.AddMinutes(-30).ToUnixTimeMilliseconds()
    $used = @(Read-LocalList 'RouteSamples' | Where-Object { [long]$_.time -gt $since } | ForEach-Object { [string]$_.exit }) + $current
    foreach ($skip in $used,@($current)) {
        $left = @($Exits | Where-Object { $_.Server -notin $skip })
        if ($left.Count) { return $left }
    }
    return $Exits
}

function Get-Ranking([bool]$WantLocal) {
    Write-Host 'Reading Obscura relay and exit lists...'
    Write-Status 'lists'
    if ($Policy.split) { $Policy = Get-BasePolicy $Policy }
    $script:CatalogOffline = $false
    $relayList = @(Read-Catalog "$ObscuraApi/relays" 'relays')
    $exitList = @((Read-Catalog "$ObscuraApi/exits2" 'exits').exits)
    Write-Host 'Reading Mullvad server details and city coordinates...'
    $mullvad = Read-Catalog $MullvadApi 'mullvad'
    $hosts = @{}
    foreach ($m in $mullvad.wireguard.relays) { $hosts[[string]$m.hostname] = $m }
    $place = {
        param($Country,$City)
        $loc = $mullvad.locations."$(([string]$Country).ToLowerInvariant())-$(([string]$City).ToLowerInvariant())"
        if ($loc) { [pscustomobject]@{Lat=[double]$loc.latitude;Lon=[double]$loc.longitude} }
    }

    $targets = @{}
    $relays = @(foreach ($r in $relayList) {
        if (!(Test-RelayCountry $Policy $r.country_code)) { continue }
        $ip = [string]$r.ip_v4
        if (!(Test-PublicAddress $ip)) { continue }
        $targets[$ip] = [Collections.Generic.List[int]]::new()
        [pscustomobject]@{ID=[string]$r.id; City=[string]$r.city_name; Code=([string]$r.country_code).ToUpperInvariant()
            Place=(& $place $r.country_code $r.city_code); IP=$ip; Ping=$null; Replies=0}
    })
    $skipped = 0
    $filtered = 0
    $exits = @(foreach ($x in $exitList) {
        $code = ([string]$x.country_code).ToUpperInvariant()
        if ($InheritedCountry -and $code -ne $InheritedCountry) { continue }
        if ($IncludeSet.Count) { if (!$IncludeSet.Contains($code)) { continue } }
        elseif ($BothHops) { if ($code -notmatch '^[A-Z]{2}$') { continue } }
        elseif (($code -eq $OriginCode) -ne $WantLocal) { continue }
        if ($ExcludeSet.Contains($code)) { continue }
        if ($SeparateCountries -and ($code -notmatch '^[A-Z]{2}$' -or $Policy.only -eq $code)) { continue }
        $m = $hosts[[string]$x.provider_id]
        $ip = if ($m) { [string]$m.ipv4_addr_in }
        if (!$m -or !$m.active -or !(Test-PublicAddress $ip)) { $skipped++; continue }
        if (($Filter.Owned -and !$m.owned) -or ($Filter.RamOnly -and !$m.stboot) -or ($Filter.Daita -and !$m.daita) -or
            ($Filter.Provider -and [string]$m.provider -ne $Filter.Provider)) { $filtered++; continue }
        if (!$targets.ContainsKey($ip)) { $targets[$ip] = [Collections.Generic.List[int]]::new() }
        [pscustomobject]@{ID=[string]$x.id; Server=[string]$x.provider_id; City=[string]$x.city_name; Code=$code
            Country=(Get-CountryName $code); Place=(& $place $x.country_code $x.city_code); IP=$ip
            Owned=[bool]$m.owned; Ram=[bool]$m.stboot; Host=[string]$m.provider; Ping=$null; Replies=0}
    })
    if (!$relays.Count) { throw 'Obscura returned no usable relays.' }
    $side = if ($WantLocal) { 'in' } else { 'outside' }
    $placeName = $Origin.EnglishName
    if ($BothHops) { $side = 'in'; $placeName = 'any country' }
    if ($IncludeSet.Count) { $side = 'in'; $placeName = (@($IncludeSet | Sort-Object | ForEach-Object { Get-CountryName $_ }) -join ', ') }
    if ($ExcludeSet.Count) { $placeName += " (not $((@($ExcludeSet | Sort-Object) -join ', ')))" }
    if (!$exits.Count) {
        if ($IncludeSet.Count) { throw "Obscura has no Mullvad exits in $placeName that match." }
        if ($WantLocal -and !$filtered) { throw "Obscura has no Mullvad exits in $($Origin.EnglishName). Choose 'Fastest exits outside $($Origin.EnglishName)' instead." }
        throw "No exits $side $placeName match. $filtered removed by filters."
    }
    if ($NewExit) { $exits = @(Select-NewExit $exits) }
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
        Write-Host "$($relays.Count) Obscura relays, $($exits.Count) exits ($skipped inactive, $filtered filtered out). Pinging $($addresses.Count) addresses."
        $sourceIp = if ($source) { $source.IP } else { $null }
        Write-Status 'ping' @{round=0; of=$Samples; count=$addresses.Count}
        for ($round=1; $round -le $Samples; $round++) {
            Test-Cancel
            Write-Host "Ping round $round of $Samples"
            $rtt = [ObscuraIcmp]::Ping($sourceIp,$addresses,$TimeoutMs,32)
            for ($i=0; $i -lt $addresses.Count; $i++) { if ($rtt[$i] -ge 0) { $targets[$addresses[$i]].Add($rtt[$i]) } }
            if ($StatusFile) {
                $low = $exits | ForEach-Object { $v = $targets[$_.IP]; if ($v.Count) { [pscustomobject]@{X=$_; Ms=($v | Measure-Object -Minimum).Minimum} } } |
                    Sort-Object Ms | Select-Object -First 1
                if ($low) { Write-Status 'ping' @{round=$round; of=$Samples; count=$addresses.Count; ms=[int]$low.Ms; server=$low.X.Server; city=$low.X.City} }
                else { Write-Status 'ping' @{round=$round; of=$Samples; count=$addresses.Count} }
            }
        }
        $needed = [math]::Ceiling(0.8*$Samples)
        foreach ($n in @($relays) + @($exits)) {
            $values = $targets[$n.IP]
            $n.Replies = $values.Count
            if ($values.Count -ge $needed) { $n.Ping = Get-Median $values }
        }

        # Entry relay. Obscura races every relay and keeps the fastest handshake: use its own last race when recent.
        $live = @($relays | Where-Object { $null -ne $_.Ping } | Sort-Object Ping,ID)
        if (!$live.Count) { throw 'No Obscura relay answered reliably. ICMP may be blocked on this connection.' }
        $race = if ($Admin) { Get-LastRelayRace ((Get-Date).AddMinutes(-30)) }
        $relay = $live[0]
        $basis = 'fastest ping'
        if ($race -and $race.Chosen) {
            $logged = $live | Where-Object { $_.ID -eq $race.Chosen } | Select-Object -First 1
            if ($logged) { $relay = $logged; $basis = "Obscura's last relay race at $($race.Time.ToString('HH:mm'))" }
        }
        if (!$relay.Place) { throw "No coordinates for relay city $($relay.City)." }
        Write-Host "`nObscura relays (entry). Obscura picks the fastest itself." -ForegroundColor Cyan
        $live | Select-Object -First 4 | ForEach-Object {
            $logMs = if ($race) { ($race.Relays | Where-Object Relay -eq $_.ID | Select-Object -First 1).Ms }
            [pscustomobject]@{Relay=$_.ID; City=$_.City; Ping="$($_.Ping) ms"; 'Obscura measured'=$(if ($null -ne $logMs) { "$logMs ms" } else { '-' })
                Replies="$($_.Replies)/$Samples"}
        } | Format-Table -AutoSize | Out-Host
        Write-Host "Expected relay: $($relay.ID), from $basis."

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
        $historyFile = Join-Path $env:LOCALAPPDATA 'Hopscura\sessions.json'
        if (Test-Path -LiteralPath $historyFile) {
            $history = [IO.File]::ReadAllText($historyFile) | ConvertFrom-Json
            $ordered = @(Get-LearnedOrder $ordered $history.servers ([DateTimeOffset]::Now.ToUnixTimeMilliseconds()) | Sort-Object Score,Total,Km,{ $_.Exit.Server })
        }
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
        Write-Host "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') | $($ranked.Count) of $($exits.Count) exits answered at least 80% of pings."
        Write-Host "`nTop $Top exits $side $placeName  |  via relay $($relay.ID) ($($relay.City), $($relay.Ping) ms)" -ForegroundColor Cyan
        $index = 0
        $best | ForEach-Object {
            $index++
            [pscustomobject]@{Rank=$index; Relay=$_.Via; Estimate="$($_.Total) ms"; 'Relay->Exit'="$($_.Leg) ms"; Direct="$($_.Exit.Ping) ms"
                Server=$_.Exit.Server; City=$_.Exit.City; Country=$_.Exit.Country
                Hosting="$($_.Exit.Host)$(if ($_.Exit.Owned) { ', owned' })$(if ($_.Exit.Ram) { ', RAM' })"}
        } | Format-Table -AutoSize -Wrap | Out-Host
        if ($best.Count -lt $Top) { Write-Host "Only $($best.Count) available." -ForegroundColor Yellow }
        Write-Host "Estimate = your ping to $($relay.ID) + estimated relay-to-exit leg. Direct = your own ping to the exit."
        Write-Host "Max $(if ($Filter.MaxPerCity) { $Filter.MaxPerCity } else { 'unlimited' }) per city. 'owned' = Mullvad-owned hardware, 'RAM' = runs from RAM only."
    }
    if ($ResultFile) {
        $rows = @(foreach ($r in $best) { [ordered]@{id=$r.Exit.ID; server=$r.Exit.Server; city=$r.Exit.City; country=$r.Exit.Code
            ms=$r.Total; direct=$r.Exit.Ping; host=$r.Exit.Host; owned=$r.Exit.Owned; ram=$r.Exit.Ram} })
        $json = ConvertTo-Json @{time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); relay=$relay.ID; exits=$rows} -Depth 4 -Compress
        try { [IO.File]::WriteAllText($ResultFile,$json) } catch { Write-Warning "Could not write ${ResultFile}: $($_.Exception.Message)" }
    }
    return [pscustomobject]@{Best=$best; Relay=$relay}
}

# ============================================================================================
# Exit test through the tunnel: interleaved rounds, jitter, failures, speed. Restores on interrupt.
# ============================================================================================
function Invoke-ExitTest($Rows) {
    $script:TestBest = $null; $script:TestBestServer = $null
    if ($CompareRoutes) { $Rounds=1; $SpeedMB=0; $PerVisit=5; $Rows=@($Rows | Select-Object -First 3) }
    $n = $Rows.Count
    $speedNote = if ($SpeedMB -gt 0) { ", plus a $SpeedMB MB download each in the last round" } else { '' }
    Write-Host "`nTEST  |  $n exits x $Rounds rounds  |  warm-up + $PerVisit new TCP connections to Cloudflare 1.1.1.1:443 per visit$speedNote" -ForegroundColor Cyan
    Write-Host 'Rounds visit the exits in a rotating order so short-lived network changes affect them equally.'
    Write-Host "Obscura reconnects for every visit, so your connection drops briefly each time. Ctrl+C restores your previous connection."
    $saved = Save-ObscuraTunnel
    $savedPolicy = Read-RoutePolicy
    $completed = $false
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
                Add-RouteSample 'Benchmarks' (New-RouteSample $state $got)
                $speed = ''
                if ($round -eq $Rounds -and $SpeedMB -gt 0) {
                    $st.Speed = Read-TunnelSpeed $source $SpeedMB
                    $speed = if ($null -ne $st.Speed) { "  |  $($st.Speed) Mbps" } else { '  |  speed test failed' }
                }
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
        Write-Host 'Lowest median wins. Exits within 2 ms of the best count as ties, and the faster download wins a tie.'
        $now = Get-ObscuraState
        if ($now.State -ne 'connected' -or $now.Exit.id -ne $win.Exit.ID) {
            Write-Host "Connecting to the winner: $($win.Exit.Server)..."
            Write-Status 'connecting' @{server=$win.Exit.Server; city=$win.Exit.City; ms=[int]$win.Median}
            $now = Connect-ObscuraExit $win.Exit.ID $win.Exit.Code
        }
        $completed = $true
        Write-Host "Connected and verified  |  $(Format-ObscuraState $now)" -ForegroundColor Green
        Write-Status 'connected' @{exit=$win.Exit.ID; server=$win.Exit.Server; city=$win.Exit.City; country=$win.Exit.Code; ms=[int]$win.Median; measured=$true}
    } finally {
        if (!$completed) {
            Write-Warning 'Test stopped before finishing. Restoring your previous Obscura connection...'
            $CancelFile = ''
            $Policy = $savedPolicy
            Set-RelayPolicy $Policy
            $script:RelayReady = $true
            Restore-ObscuraTunnel $saved
        }
    }
}

function Invoke-ConnectExit($Row) {
    # Windows PowerShell serializes an empty subexpression as {}. Direct
    # connections have no ranking estimate, so emit an explicit JSON null.
    $estimate = $null
    if ($null -ne $Row.Total) { $estimate = [int]$Row.Total }
    Write-Host "Connecting to $($Row.Exit.Server) ($($Row.Exit.City))..."
    Write-Status 'connecting' @{server=$Row.Exit.Server; city=$Row.Exit.City; ms=$estimate}
    $start = Get-Date
    $state = Connect-ObscuraExit $Row.Exit.ID $Row.Exit.Code
    Write-Host "Connected and verified  |  $(Format-ObscuraState $state)" -ForegroundColor Green
    Write-Status 'connected' @{exit=$Row.Exit.ID; server=$Row.Exit.Server; city=$Row.Exit.City; country=$Row.Exit.Code; ms=$estimate}
    $race = Get-LastRelayRace $start.AddSeconds(-1)
    if ($race) { Write-Host "Obscura's relay race: $(Format-RelayRace $race)" }
}

# ============================================================================================
# Custom DNS
# Obscura's service forces every lookup to its DNS with a Windows NRPT rule and rewrites it on each
# (re)connect. Custom DNS replaces the rule's servers, and a SYSTEM task re-applies them after reconnects.
# Encrypted DNS uses Windows' own DNS over HTTPS with fallback to plain DNS turned off.
# ============================================================================================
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

function Format-DnsState {
    $config = Get-DnsTaskConfig
    $now = Get-NrptServers
    if ($config) {
        $obscuraOwn = $now -match '^(10\.64\.0\.1|100\.64\.0\.\d+)$'
        $ok = if ($null -eq $now) { 'Obscura disconnected, applies on connect' }
              elseif ($obscuraOwn) { 're-applying' }
              elseif ($config.nextdns -or $now -eq ($config.servers -join ';')) { 'active' } else { 're-applying' }
        $servers = ''
        if ($config.nextdns) {
            $picked = (Get-ItemProperty -LiteralPath $StateKey -Name NextDnsServers -ErrorAction SilentlyContinue).NextDnsServers
            if ($picked) { $servers = "  servers: $picked" }
        }
        return "$($config.label)  [$ok]$servers"
    }
    if ($null -eq $now) { return 'Windows default (Obscura disconnected)' }
    if ($now -match '^100\.64\.0\.') { return "Obscura with content blocking ($now)" }
    return "Obscura default ($now)"
}

function Remove-CustomDns([switch]$KeepRule) {
    $config = Get-DnsTaskConfig
    $task = Get-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
    if ($task) {
        Stop-ScheduledTask -TaskName $DnsTaskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $DnsTaskName -Confirm:$false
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
        Remove-ItemProperty -LiteralPath $StateKey -Name NextDnsServers,NextDnsUpdated -ErrorAction SilentlyContinue
    }
    if (!$KeepRule -and (Test-Path -LiteralPath $NrptKey)) {
        $default = @(Get-ObscuraAdapterDns)
        if ($default.Count) { Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value ($default -join ';') }
        Clear-DnsClientCache
    }
}

function Register-DnsKeeper([string]$Script,$Description) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($Script))
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew
    $text = ConvertTo-Json -Compress -Depth 5 $Description
    Register-ScheduledTask -TaskName $DnsTaskName -Description $text -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName $DnsTaskName
}

# Fixed servers. The keeper only changes Obscura's own rule, and only while it exists (Obscura connected).
function Set-CustomDns([string]$Label,[string[]]$Servers,[string]$Template) {
    Remove-CustomDns -KeepRule
    $doh = @()
    if ($Template) {
        foreach ($ip in $Servers) {
            $old = Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue
            $prev = if ($old) { @{template=$old.DohTemplate; auto=[bool]$old.AutoUpgrade; fallback=[bool]$old.AllowFallbackToUdp} } else { $null }
            if ($old) { Set-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
            else { Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
            $doh += @{ip=$ip; prev=$prev}
        }
    }
    $want = $Servers -join ';'
    $keeper = @"
`$k = '$($NrptKey -replace "'","''")'
`$want = '$want'
while (`$true) {
    try {
        `$v = (Get-ItemProperty -LiteralPath `$k -Name GenericDNSServers -ErrorAction Stop).GenericDNSServers
        if (`$v -ne `$want) { Set-ItemProperty -LiteralPath `$k -Name GenericDNSServers -Value `$want; Clear-DnsClientCache }
    } catch {}
    Start-Sleep -Seconds 2
}
"@
    Register-DnsKeeper $keeper @{label=$Label; servers=$Servers; doh=$doh}
    if (Test-Path -LiteralPath $NrptKey) { Set-ItemProperty -LiteralPath $NrptKey -Name GenericDNSServers -Value $want }
    Clear-DnsClientCache
    Write-Host "Custom DNS set: $Label" -ForegroundColor Green
    Write-Host "A background task ('$DnsTaskName', runs as SYSTEM) re-applies it within 2 s after Obscura reconnects."
    Write-Host 'Choose "Obscura default" in this menu to remove it.'
}

# NextDNS with its nearest servers. NextDNS's anycast addresses can route far away (e.g. Madrid from Amsterdam),
# so after every Obscura (re)connect the keeper does what ping.nextdns.io does: it fetches NextDNS's list of
# servers near the VPN exit, times a TCP connection to each through the tunnel, and uses the two fastest,
# preferring two different hosting companies. Obscura's own DNS still works at that moment, which makes the
# lookup possible. Anycast is the fallback, and a once-a-minute health check falls back to it if lookups fail.
function Set-NextDns([string]$Label,[string]$Template) {
    Remove-CustomDns -KeepRule
    $anycast = @('45.90.28.0','45.90.30.0')
    foreach ($ip in $anycast) {
        if (Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue) {
            Set-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null
        } else { Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $Template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
    }
    $keeper = @'
$k = '__NRPT__'
$template = '__TEMPLATE__'
$state = '__STATE__'
$anycast = @('45.90.28.0','45.90.30.0')
$curl = Join-Path $env:SystemRoot 'System32\curl.exe'
$current = ''
$lastCheck = Get-Date
$fails = 0
function Measure-Edge($ip) {
    $t = @(foreach ($i in 1..3) {
        $o = & $curl -s -o NUL -m 4 -w '%{time_connect}' --resolve "dns.nextdns.io:443:$ip" 'https://dns.nextdns.io/' 2>$null
        if ($LASTEXITCODE -eq 0 -and $o) { [double]::Parse($o,[Globalization.CultureInfo]::InvariantCulture)*1000 }
    })
    if ($t.Count -ge 2) { return (@($t | Sort-Object))[1] }
}
function Select-Edges {
    try { $list = @((& $curl -s -m 8 'https://dns.nextdns.io/servers') -join '' | ConvertFrom-Json) } catch { return }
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
    if (Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue) {
        Set-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null
    } else { Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $template -AllowFallbackToUdp $false -AutoUpgrade $true | Out-Null }
}
while ($true) {
    try {
        $v = (Get-ItemProperty -LiteralPath $k -Name GenericDNSServers -ErrorAction Stop).GenericDNSServers
        if ($v -ne $current) {
            Start-Sleep -Seconds 1
            $edges = @(Select-Edges)
            $ips = if ($edges.Count) { @($edges.IP) } else { $anycast }
            foreach ($ip in $ips) { Set-Doh $ip }
            Get-DnsClientDohServerAddress | Where-Object { $_.DohTemplate -eq $template -and $_.ServerAddress -notin ($ips + $anycast) } |
                ForEach-Object { Remove-DnsClientDohServerAddress -ServerAddress $_.ServerAddress -ErrorAction SilentlyContinue }
            $current = $ips -join ';'
            Set-ItemProperty -LiteralPath $k -Name GenericDNSServers -Value $current
            Clear-DnsClientCache
            $note = if ($edges.Count) { ($edges | ForEach-Object { "$($_.Name) $($_.Ms) ms" }) -join ', ' } else { 'anycast fallback' }
            if (!(Test-Path -LiteralPath $state)) { $null = New-Item -Path $state -Force }
            Set-ItemProperty -LiteralPath $state -Name NextDnsServers -Value $note
            Set-ItemProperty -LiteralPath $state -Name NextDnsUpdated -Value (Get-Date -Format o)
            $fails = 0
            $lastCheck = Get-Date
        } elseif (((Get-Date) - $lastCheck).TotalSeconds -ge 60) {
            $lastCheck = Get-Date
            try {
                $null = Resolve-DnsName -Name "$([guid]::NewGuid().ToString('N')).test.nextdns.io" -Type A -DnsOnly -QuickTimeout -ErrorAction Stop
                $fails = 0
            } catch {
                $fails++
                if ($fails -ge 2 -and $current -ne ($anycast -join ';')) {
                    $current = $anycast -join ';'
                    Set-ItemProperty -LiteralPath $k -Name GenericDNSServers -Value $current
                    Clear-DnsClientCache
                    if (Test-Path -LiteralPath $state) { Set-ItemProperty -LiteralPath $state -Name NextDnsServers -Value 'anycast fallback (nearest servers stopped answering)' }
                }
            }
        }
    } catch {}
    Start-Sleep -Seconds 2
}
'@
    $keeper = $keeper.Replace('__NRPT__',$NrptKey.Replace("'","''")).Replace('__TEMPLATE__',$Template.Replace("'","''")).Replace('__STATE__',$StateKey.Replace("'","''"))
    Remove-ItemProperty -LiteralPath $StateKey -Name NextDnsUpdated -ErrorAction SilentlyContinue
    Register-DnsKeeper $keeper @{label=$Label; nextdns=$true; template=$Template; servers=$anycast}
    Write-Host "NextDNS set: $Label" -ForegroundColor Green
    if (Test-Path -LiteralPath $NrptKey) {
        Write-Host 'Finding the nearest NextDNS servers through the VPN...'
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do { Start-Sleep -Milliseconds 500; $done = (Get-ItemProperty -LiteralPath $StateKey -Name NextDnsUpdated -ErrorAction SilentlyContinue) }
        while (!$done -and $clock.Elapsed.TotalSeconds -lt 30)
        $picked = (Get-ItemProperty -LiteralPath $StateKey -Name NextDnsServers -ErrorAction SilentlyContinue).NextDnsServers
        if ($done) { Write-Host "Using: $picked" } else { Write-Warning 'Still choosing servers. Check the DNS line in the menu in a moment.' }
    } else { Write-Host 'Obscura is disconnected. The nearest servers are chosen when it connects.' }
    Write-Host "A background task ('$DnsTaskName', runs as SYSTEM) picks the nearest servers again after every Obscura reconnect."
    Write-Host 'Choose "Obscura default" in this menu to remove it.'
}

function Test-CurrentDns {
    Clear-DnsClientCache
    Start-Sleep -Milliseconds 500
    try { $null = Resolve-DnsName 'example.com' -Type A -QuickTimeout -ErrorAction Stop; Write-Host 'Lookups work (example.com resolved).' -ForegroundColor Green }
    catch { Write-Warning "Lookups failed: $($_.Exception.Message)" }
    $json = (& "$env:SystemRoot\System32\curl.exe" -s -L -m 10 https://test.nextdns.io) -join ''
    try {
        $o = $json | ConvertFrom-Json
        if ($o.status -eq 'ok') {
            Write-Host "NextDNS check: in use, protocol $($o.protocol), $(if ($o.profile) { 'your profile is applied' } else { 'no profile' }), server $($o.server)"
        } else { Write-Host "NextDNS check: not using NextDNS (status $($o.status))." }
    } catch { Write-Host 'NextDNS check: no answer.' }
}

# The NextDNS profile is remembered per Windows user in the registry, never in this file,
# so the .cmd stays portable and safe to share.
function Get-SavedNextDns {
    $item = Get-ItemProperty -LiteralPath $SettingsKey -ErrorAction SilentlyContinue
    if ($item -and $item.NextDnsProfile -match '^[0-9a-f]{6}$') {
        return [pscustomobject]@{Profile=[string]$item.NextDnsProfile; Device=[string]$item.NextDnsDevice}
    }
    # Set up before profiles were saved: recover it from the active encrypted DNS entry.
    $entry = Get-DnsClientDohServerAddress -ServerAddress '45.90.28.0' -ErrorAction SilentlyContinue
    if ($entry -and $entry.DohTemplate -match '^https://dns\.nextdns\.io/([0-9a-f]{6})(?:/([A-Za-z0-9\-]+))?$') {
        return [pscustomobject]@{Profile=$Matches[1]; Device=[string]$Matches[2]}
    }
}

function Save-NextDns([string]$Id,[string]$Device) {
    if (!(Test-Path -LiteralPath $SettingsKey)) { $null = New-Item -Path $SettingsKey -Force }
    Set-ItemProperty -LiteralPath $SettingsKey -Name NextDnsProfile -Value $Id
    Set-ItemProperty -LiteralPath $SettingsKey -Name NextDnsDevice -Value $Device
}

function Show-DnsMenu {
    while ($true) {
        $physical = Get-PhysicalAdapter
        $lan = if ($physical) { @((Get-DnsClientServerAddress -InterfaceIndex $physical.Index -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses) } else { @() }
        Write-Host "`nDNS  |  now: $(Format-DnsState)" -ForegroundColor Cyan
        Write-Host '[1] NextDNS, encrypted (DNS over HTTPS), through the VPN   - needs your profile ID'
        Write-Host "[2] My network's DNS ($(if ($lan.Count) { $lan -join ', ' } else { 'none found' }), from DHCP)  - outside the VPN"
        Write-Host '[3] Custom servers, optional DNS over HTTPS'
        Write-Host '[4] Obscura default (Mullvad DNS)  - removes custom DNS'
        Write-Host '[T] Test the DNS now in use'
        if (Get-SavedNextDns) { Write-Host '[F] Forget the saved NextDNS profile on this PC' }
        $c = Read-Choice '[Enter] Back'
        try {
            switch ($c.ToUpperInvariant()) {
                '1' {
                    $saved = Get-SavedNextDns
                    $id = ''
                    $device = ''
                    if ($saved) {
                        $shown = $saved.Profile + $(if ($saved.Device) { ", device $($saved.Device -replace '--',' ')" } else { '' })
                        $answer = Read-Choice "Saved NextDNS profile: $shown.  [Enter] Use it   [N] Enter a different one"
                        if ($answer -eq '') { $id = $saved.Profile; $device = $saved.Device }
                    }
                    if (!$id) {
                        $id = Read-Choice 'NextDNS profile ID (6 characters, my.nextdns.io > Setup)'
                        if ($id -notmatch '^[0-9a-fA-F]{6}$') { Write-Warning 'That is not a 6-character NextDNS profile ID.'; continue }
                        $device = Read-Choice 'Device name for NextDNS logs (optional, Enter to skip)'
                        $device = ($device -replace '[^A-Za-z0-9 \-]','').Trim() -replace ' ','--'
                    }
                    $id = $id.ToLowerInvariant()
                    Save-NextDns $id $device
                    $template = "https://dns.nextdns.io/$id" + $(if ($device) { "/$device" } else { '' })
                    Set-NextDns "NextDNS $id, encrypted, via VPN, nearest servers" $template
                    Test-CurrentDns
                }
                '2' {
                    if (!$lan.Count) { Write-Warning 'No DNS server found on your network adapter.'; continue }
                    Write-Host 'Lookups will go to your router outside the VPN. Your router''s DNS settings (e.g. NextDNS) apply,'
                    Write-Host 'and the DNS provider sees your home IP address, not the VPN exit.' -ForegroundColor Yellow
                    if ((Read-Choice 'Type YES to use it') -ne 'YES') { continue }
                    Set-CustomDns "Network DNS $($lan -join ', '), outside VPN" $lan ''
                    Test-CurrentDns
                }
                '3' {
                    $list = @((Read-Choice 'DNS server IP addresses, comma separated') -split '[,; ]+' | Where-Object { $_ })
                    $bad = @($list | Where-Object { $ip = $null; ![Net.IPAddress]::TryParse($_,[ref]$ip) })
                    if (!$list.Count -or $bad.Count) { Write-Warning "Not valid IP addresses: $($bad -join ', ')"; continue }
                    $template = Read-Choice 'DNS over HTTPS template, e.g. https://dns.quad9.net/dns-query (Enter for plain DNS)'
                    if ($template -and $template -notmatch '^https://[^/\s]+/\S*$') { Write-Warning 'The template must start with https:// and include a path, e.g. https://host/dns-query'; continue }
                    $kind = if ($template) { 'encrypted' } else { 'plain' }
                    Set-CustomDns "Custom $($list -join ', '), $kind" $list $template
                    Test-CurrentDns
                }
                '4' { Remove-CustomDns; Write-Host 'Back to Obscura default DNS.' -ForegroundColor Green; Test-CurrentDns }
                'T' { Test-CurrentDns }
                'F' { Remove-ItemProperty -LiteralPath $SettingsKey -Name NextDnsProfile,NextDnsDevice -ErrorAction SilentlyContinue; Write-Host 'Saved NextDNS profile forgotten. Active DNS is unchanged.' -ForegroundColor Green }
                '' { return }
            }
        } catch { Write-Warning $_.Exception.Message }
    }
}

# ============================================================================================
# Obscura settings
# ============================================================================================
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
        Write-Host ("  [A] Connect automatically when Obscura starts       {0}" -f $(if ($status.autoConnect) { 'On' } else { 'Off' }))
        Write-Host '  [K] Rotate WireGuard key'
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
                $null = Invoke-ObscuraService @{rotateWgKey=@{}}
                Write-Host 'WireGuard key rotated. It is used from the next connect.' -ForegroundColor Green
            } elseif ($c -eq 'R' -or $c -eq 'r') { Invoke-ObscuraReconnect }
        } catch { Write-Warning $_.Exception.Message }
    }
}

# ============================================================================================
# Connect to one exit by its Obscura id (the Stream Deck dial picks exits this way)
# ============================================================================================
function Connect-ExitById([string]$Id) {
    if ($Id -notmatch '^[a-z0-9][a-z0-9-]{2,63}$') { throw "'$Id' is not an Obscura exit id, e.g. mullvad-nl-ams-wg-005." }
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
    Invoke-ConnectExit ([pscustomobject]@{Total=$null; Exit=[pscustomobject]@{ID=[string]$x.id; Server=[string]$x.provider_id
        City=[string]$x.city_name; Code=([string]$x.country_code).ToUpperInvariant()}})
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
#   latency  the median of the last 5 is above the limit, counted from the median of the first 3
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
    if ($all.Count -ge 3) {
        $base = @(foreach ($v in $all[0..2]) { if ($null -ne $v) { $v } })
        if ($base.Count -ge 2) {
            $median = Get-Median $base
            $limit = $median*(1 + $Percent/100.0) + $Extra
            $report.baseline = [int][math]::Round($median)
            $report.limit = [int][math]::Round($limit)
        }
    }
    if (!$report.ready) { return $report }
    if ($failed -ge 3) { $report.health = 'slow'; $report.reason = 'loss' }
    elseif ($null -ne $limit -and $ok.Count -ge 3 -and (Get-Median $ok) -gt $limit) { $report.health = 'slow'; $report.reason = 'latency' }
    return $report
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

function Invoke-Monitor {
    $lastNetworkPoll = [datetime]::MinValue
    $network = ''; $handled = ''; $binding = ''; $blockedReason = ''; $networkError = ''
    $recorded = [datetime]::MinValue
    $interval = 20      # seconds between latency samples
    $samples = [Collections.Generic.List[object]]::new()
    $exitId = $null; $lastMs = $null; $health = 'ok'; $lastLine = ''
    $lastSample = [datetime]::MinValue; $lastSwitch = [datetime]::MinValue
    if (!$StatusFile) { Write-Host "Watching Obscura. Latency through the tunnel every $interval s. Ctrl+C to stop." -ForegroundColor Cyan }
    while ($true) {
        if ($HeartbeatFile) {
            $beat = Get-Item -LiteralPath $HeartbeatFile -ErrorAction SilentlyContinue
            if (!$beat -or ((Get-Date) - $beat.LastWriteTime).TotalSeconds -gt 20) { return }
        }
        if ($HeartbeatFile -and ((Get-Date)-$lastNetworkPoll).TotalSeconds -ge 10) {
            try {
                $recentRoutes = @(Read-LocalList 'RouteSamples' | Select-Object -First 12)
                $recentBenchmarks = @(Read-LocalList 'Benchmarks' | Select-Object -First 10)
            } catch { $recentRoutes=@(); $recentBenchmarks=@() }
            $lastNetworkPoll = Get-Date
            try {
                $seen = Get-NetworkName
                $binding = Get-NetworkBinding $seen @(Read-LocalList 'Networks')
                $networkError = ''
                if (!$seen -or !$binding) { $handled = '' }
                elseif ($seen -ceq $network -and $handled -cne "$seen|$binding") {
                    if (Request-NetworkProfile $binding) { $handled = "$seen|$binding" }
                }
                $network = $seen
            } catch { $networkError = $_.Exception.Message }
        }
        $err = $null
        try { $s = Get-ObscuraState } catch { $s = $null; $err = $_.Exception.Message }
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
                        } catch { $err = $_.Exception.Message }
                    }
                } elseif (!$violation) { $blockedReason = '' }
            }
            if ($s.Exit.id -ne $exitId -or $lastRelay -ne $s.Relay.id) { $lastRelay=$s.Relay.id; $exitId = $s.Exit.id; $samples.Clear(); $lastMs = $null; $health = 'ok'; $lastSample = [datetime]::MinValue }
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
                $samples.Add($ms)
                if ($samples.Count -gt 40) { $samples.RemoveAt(3) }     # keep the first 3 as the baseline
                $lastMs = $ms
            }
        } else { $exitId = $null; $samples.Clear(); $lastMs = $null; $health = 'ok' }

        # Worked out every pass, so a changed limit applies at once.
        $limits = Read-SlowLimits
        $quality = Get-HealthReport $samples $limits.percent $limits.extra
        $health = $quality.health
        $data = @{state=$(if ($s) { $s.State } else { 'unknown' }); slowPercent=$limits.percent; slowExtraMs=$limits.extra}
        foreach ($field in $quality.Keys) { $data[$field] = $quality[$field] }
        $data.network=$network; $data.networkProfile=$binding; $data.networkError=$networkError
        $data.blocked=$blockedReason
        $data.routes=$recentRoutes; $data.benchmarks=$recentBenchmarks
        if ($err) {
            $data.text = $err
            if (!(Get-Service -Name 'Obscura VPN Service' -ErrorAction SilentlyContinue)) { $data.missing = $true }
        }
        if ($s -and $s.ConnectError) { $data.connectError = [string]$s.ConnectError }
        if ($exitId) {
            $data.exit = $exitId; $data.server = [string]$s.Exit.provider_id; $data.city = [string]$s.Exit.city_name
            $data.country = ([string]$s.Exit.country_code).ToUpperInvariant(); $data.relay = [string]$s.Relay.id
            $data.relayCity = [string]$s.Relay.city_name
            $data.relayCountry = ([string]$s.Relay.country_code).ToUpperInvariant()
            $data.transport = [string]$s.Transport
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
                    Add-RouteSample 'RouteSamples' (New-RouteSample $s (,$lastMs))
                } catch { $data.historyError = $_.Exception.Message }
            }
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
        Start-Sleep -Seconds 1
    }
}

# ============================================================================================
# Leak check: where traffic and DNS lookups come out, using Mullvad's own check (am.i.mullvad.net)
# ============================================================================================
function Invoke-LeakCheck {
    Write-Host 'Checking where your traffic and DNS lookups come out (am.i.mullvad.net)...'
    $me = Read-Json 'https://am.i.mullvad.net/json'
    $token = -join (1..24 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    # The random hostname is unique. Leave the system DNS cache intact.
    for ($i = 1; $i -le 2; $i++) { try { $null = Resolve-DnsName "$token.dnsleak.am.i.mullvad.net" -Type A -QuickTimeout -ErrorAction Stop } catch {} }
    Start-Sleep -Milliseconds 1000
    $resolvers = @(Read-Json "https://am.i.mullvad.net/dnsleak/$token" | Where-Object { $_ })
    $state = if ($Admin -and $ObscuraInstalled) { try { Get-ObscuraState } catch { $null } }
    # DNS servers you chose: the ones in Windows' DNS policy (set by Obscura or by this tool's custom DNS), plus NextDNS
    # when its own test says you are using it.
    $chosen = @(Get-DnsClientNrptPolicy -ErrorAction SilentlyContinue | ForEach-Object { $_.NameServers } | Where-Object { $_ })
    $next = $null
    try { $next = ((& "$env:SystemRoot\System32\curl.exe" -s -L -m 10 https://test.nextdns.io) -join '') | ConvertFrom-Json } catch {}
    if ($next -and $next.status -eq 'ok') { $chosen += [string]$next.destIP }

    $exitOk = [bool]$me.mullvad_exit_ip
    $via = if ($exitOk) { "Mullvad exit $($me.mullvad_exit_ip_hostname)" } else { 'not a Mullvad exit' }
    Write-Host "`nTraffic  $($me.ip)  $($me.city), $($me.country)  |  $via" -ForegroundColor $(if ($exitOk) { 'Green' } else { 'Yellow' })
    if (!$resolvers.Count) { Write-Warning 'DNS: no lookup reached the test server, so DNS could not be checked.' }
    $unknown = @()
    foreach ($r in $resolvers) {
        $mine = $r.mullvad_dns -or ([string]$r.ip -in $chosen)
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
    if ($state -and $state.State -ne 'connected') { Write-Host 'Obscura is not connected, so traffic goes out directly. That is expected.' }
    elseif (!$exitOk) { Write-Host 'Traffic is NOT going through the VPN.' -ForegroundColor Red }
    elseif ($dnsOk) { Write-Host 'No leaks: traffic goes through the VPN, and DNS goes to Mullvad DNS or the DNS you chose.' -ForegroundColor Green }
    elseif ($resolvers.Count) { Write-Host "Traffic goes through the VPN, but DNS lookups also reach $(@($unknown | ForEach-Object { $_.ip }) -join ', '), which is neither Mullvad DNS nor DNS you chose. This may be a DNS leak." -ForegroundColor Red }
    if ($StatusFile -and $env:HOPSCURA_DECK_CHECK -eq '1') {
        Write-Status 'leak' @{mullvad=$exitOk; dnsOk=$dnsOk; checked=$resolvers.Count; connected=($state.State -eq 'connected'); exit=$state.Exit.id}
        return
    }
    Write-Status 'leak' @{ip=[string]$me.ip; country=[string]$me.country; mullvad=$exitOk; exit=[string]$me.mullvad_exit_ip_hostname
        dns=@($resolvers | ForEach-Object { [string]$_.ip }); dnsOk=$dnsOk}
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
        Set-ObscuraTunnel $null $false
        Wait-ObscuraDisconnected
        Write-Host 'Disconnected.' -ForegroundColor Green
        Write-Status 'disconnected'
    } catch { Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
    return
}
Move-LegacyState
if ($Migrate) { return }
$Policy = Read-RoutePolicy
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
$InheritedCountry = ''
if ($Policy.strict -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName -and ($ExitId -or !$StrictCountries)) {
    # An unscoped recovery or direct selection must not silently move the strict pin.
    $InheritedCountry = $Policy.exitCountry
    if ($InheritedCountry -notmatch '^[a-z]{2}$') { throw 'Invalid saved strict country. Reset the relay policy.' }
    $StrictCountries = $true
    if ($Policy.split) { $SeparateCountries=$true }
}
if (!$RelayCountries -and !$ExcludeRelays -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName) {
    if ($Policy.split) { $SeparateCountries=$true }
    if ($Policy.strict) { $StrictCountries=$true }
}
if ($RelayCountries -or $ExcludeRelays) {
    if ($ClearRelayFilter) { throw 'Cannot clear and apply relay filters together.' }
    $Policy = New-RelayPolicy $RelayCountries $ExcludeRelays
} elseif ($ClearRelayFilter) {
    $Policy = New-RelayPolicy '' ''
    if (!$Where -and !$ExitId -and !$RankOnly) { Set-RelayPolicy $Policy; return }
}
if ($ProfileName) { . Select-RouteProfile $ProfileName }
if ($ExitId) {
    if ($ProfileName -or $BothHops -or $Where) {
        $OriginCode = if ($CountryCode) { (Get-CountryRegion $CountryCode).TwoLetterISORegionName } else { (Get-WindowsCountry).TwoLetterISORegionName }
    }
    if ($BothHops) { . Use-BothHopPolicy }
    if (!(Test-Elevated)) { throw "-ExitId needs Administrator rights." }
    try { Write-Status 'start'; Test-Cancel; Connect-ExitById $ExitId }
    catch {
        if ($_.Exception -is [OperationCanceledException]) { Write-Status 'cancelled'; Write-Host 'Cancelled.'; exit 2 }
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
if ($LeakCheck -and $env:HOPSCURA_DECK_CHECK -eq '1') {
    $Admin = Test-Elevated
    $ObscuraInstalled = $true
    if ((Get-ObscuraState).State -ne 'connected') { throw 'Connect first' }
    Invoke-LeakCheck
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
    if ($c -match '^[0-9]+$' -and [int]$c -ge 1 -and [int]$c -le $best.Count) { Invoke-ConnectExit $best[[int]$c-1] }
    elseif ($c -eq 'T') { Invoke-ExitTest $best }
}

if ($LeakCheck) {
    try { Invoke-LeakCheck } catch { Write-Status 'error' @{text=$_.Exception.Message}; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }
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
        if ($_.Exception -is [OperationCanceledException]) { Write-Status 'cancelled'; Write-Host 'Cancelled.'; exit 2 }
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
    if ($Filter.RamOnly) { $filters += 'RAM-only' }
    if ($Filter.Daita) { $filters += 'DAITA' }
    if ($Filter.Provider) { $filters += "host $($Filter.Provider)" }
    $filters += "max $(if ($Filter.MaxPerCity) { $Filter.MaxPerCity } else { 'unlimited' }) per city"
    Write-Host "`n==================== HOPSCURA ====================" -ForegroundColor Cyan
    Write-Host $line
    if ($Control) {
        if ($current.State -eq 'connected') { Write-Host "Route: $(Get-LiveRoute $current) | $($current.Relay.country_code) -> $($current.Exit.country_code)" }
        $activePolicy = Read-RoutePolicy
        Write-Host "Persistent relay filter | allow: $($activePolicy.only) | exclude: $($activePolicy.exclude)"
        Write-Host '[R] Apply relay filter   [C] Clear firewall filter   [S] Save profile   [P] Connect profile'
    }
    Write-Host "[M] Privacy Mode: $([bool]$PrivacyMode)"
    if ($Control) { Write-Host "DNS: $(Format-DnsState)" }
    $rankLabel = if ($PrivacyMode) { 'Private shortlist' } else { 'Fastest exits' }
    Write-Host "[1] $rankLabel in $country"
    Write-Host "[2] $rankLabel outside $country"
    Write-Host "[3] Server filters: $($filters -join ', ')"
    if ($Control) {
        Write-Host '[4] DNS: custom DNS, NextDNS, network DNS'
        Write-Host '[5] Obscura settings: content blocking, experimental features'
        Write-Host '[6] Connect / disconnect'
    }
    if ($Control) {
        Write-Host "[A] Connect both hops outside $country   [X] Connect excluding countries on both hops"
        Write-Host '    Replaces the persistent relay filter. C clears it.'
    }
    Write-Host "[D] Different countries: $([bool]$SeparateCountries)   [E] Strict countries: $([bool]$StrictCountries)"
    Write-Host '[B] Benchmark top three and connect   [H] Route history   [N] Network profiles   [F] Firewall'
    Write-Host '[7] Leak check: do traffic and DNS go through the VPN?'
    if ($Control) { Write-Host '[8] Watch the connection: latency through the tunnel every 20 s, Ctrl+C to stop' }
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
                    $Policy = Read-RoutePolicy
                }
            } }
            'D' { $SeparateCountries = !$SeparateCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter=$true }
            'E' { $StrictCountries = !$StrictCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter=$true }
            'B' { if ($Control) { try { $CompareRoutes=$true; Invoke-RankAndAct $false 'T' } finally { $CompareRoutes=$false } } }
            'H' { foreach ($kind in 'Benchmarks','RouteSamples') {
                Write-Host $kind
                Read-LocalList $kind | Select-Object -First 20 | Format-Table @{n='When';e={[DateTimeOffset]::FromUnixTimeMilliseconds($_.time).LocalDateTime}},relay,entry,exit,country,ms,jitter,failed,attempts -AutoSize | Out-Host
            } }
            'N' { Show-NetworkProfiles }
            'F' { if ($Control) { if ((Read-Choice 'Refresh blocked IPs first? [Y/N]') -eq 'Y') { Set-RelayPolicy (Read-RoutePolicy) }; Get-FirewallReport } }
            'M' { $PrivacyMode = !$PrivacyMode }
            'R' { if ($Control) {
                $next = New-RelayPolicy (Read-Choice 'Allow only relay countries (DE,NL or blank)') (Read-Choice 'Exclude relay countries (GB,US or blank)')
                if (!$next.only -and !$next.exclude) { throw 'Use C to clear the filter.' }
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
                $name = Read-Choice 'Connect profile (replaces the persistent relay filter)'
                if ($name) {
                    $priorPrivacy = $PrivacyMode; $priorSplit=$SeparateCountries; $priorStrict=$StrictCountries
                    try {
                        . Select-RouteProfile $name
                        Invoke-RankAndAct ($Where -eq 'Local') $Action
                    } finally {
                        $ProfileName = ''; $ClearRelayFilter = $false; $script:RelayReady = $false
                        $BothHops = ''; $AvoidCountries = ''
                        $PrivacyMode = $priorPrivacy; $SeparateCountries=$priorSplit; $StrictCountries=$priorStrict
                        $Policy = Read-RoutePolicy
                        $IncludeSet = ConvertTo-CountrySet $ExitCountries 'Exits'
                        $ExcludeSet = ConvertTo-CountrySet $ExcludeCountries 'Excluded exits'
                    }
                }
            } }
            '1' { Invoke-RankAndAct $true '' }
            '2' { Invoke-RankAndAct $false '' }
            '3' {
                Write-Host '[1] Mullvad-owned servers only   [2] RAM-only servers   [3] DAITA servers   [4] Hosting company   [5] Max per city   [6] Clear all'
                $f = Read-Choice 'Choose'
                switch ($f) {
                    '1' { $Filter.Owned = !$Filter.Owned }
                    '2' { $Filter.RamOnly = !$Filter.RamOnly }
                    '3' { $Filter.Daita = !$Filter.Daita }
                    '4' { $Filter.Provider = Read-Choice 'Hosting company exactly as Mullvad lists it, e.g. M247, xtom, DataPacket (Enter for any)' }
                    '5' { $v = Read-Choice 'Max exits per city (0 = no limit)'; if ($v -match '^[0-9]+$') { $Filter.MaxPerCity = [int]$v } }
                    '6' { $Filter.Owned = $false; $Filter.RamOnly = $false; $Filter.Daita = $false; $Filter.Provider = ''; $Filter.MaxPerCity = 2 }
                }
            }
            '4' { if ($Control) { Show-DnsMenu } }
            '5' { if ($Control) { Show-SettingsMenu } }
            '6' {
                if ($Control) {
                    $s = Get-ObscuraState
                    if ($s.State -eq 'disconnected') {
                        Set-ObscuraTunnel $s.LastExit $true
                        Write-Host "Connected: $(Format-ObscuraState (Wait-ObscuraConnected $null))" -ForegroundColor Green
                    } else { Set-ObscuraTunnel $null $false; Wait-ObscuraDisconnected; Write-Host 'Disconnected.' -ForegroundColor Green }
                }
            }
            '7' { Invoke-LeakCheck }
            '9' { Show-SessionHistory }
            '8' { if ($Control) { try { Invoke-Monitor } catch [Management.Automation.PipelineStoppedException] {} } }
            'Q' { return }
        }
    } catch { Write-Warning $_.Exception.Message }
}
