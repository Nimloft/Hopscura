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
    if ($Filter.RamOnly) { $limits += 'You allow only servers that run from RAM.' }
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
        if (!$List) { $List = @(Read-Json "$ObscuraApi/relays") }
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

