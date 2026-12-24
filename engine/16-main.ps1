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
        # Without a profile, the companies this connection had to avoid still count, and so does allowing only Mullvad's own servers or only those that run from RAM.
        if (!$ProfileName) {
            $made = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
            if ($made -and $made.exit -ceq [string]$before.Exit.id) {
                if (!$HostSet.Count) { $HostSet = ConvertTo-HostSet $made.hosts }
                if ($made.owned -eq $true) { $Filter = $Filter.Clone(); $Filter.Owned = $true }
                if ($made.ram -eq $true) { $Filter = $Filter.Clone(); $Filter.RamOnly = $true }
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
    if ($Filter.RamOnly) { $filters += 'RAM-only' }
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
                Write-Host '[1] Mullvad-owned servers only   [2] RAM-only servers   [3] Hosting company   [4] Max per city   [5] Clear all'
                $f = Read-Choice 'Choose'
                switch ($f) {
                    '1' { $Filter.Owned = !$Filter.Owned }
                    '2' { $Filter.RamOnly = !$Filter.RamOnly }
                    '3' {
                        Write-Host "Mullvad's hosting companies: $($HostNames -join ', ')"
                        $keep = Read-Choice 'Only these, e.g. M247,xtom (Enter for any)'
                        $never = Read-Choice 'Never these, e.g. DataPacket (Enter for none)'
                        $null = ConvertTo-HostSet $keep; $HostSet = ConvertTo-HostSet $never
                        $Filter.Provider = $keep; $ExcludeProvider = $never
                    }
                    '4' { $v = Read-Choice 'Max exits per city (0 = no limit)'; if ($v -match '^[0-9]+$') { $Filter.MaxPerCity = [int]$v } }
                    '5' { $Filter.Owned = $false; $Filter.RamOnly = $false; $Filter.Provider = ''; $Filter.MaxPerCity = 2; $ExcludeProvider = ''; $HostSet = ConvertTo-HostSet '' }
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
