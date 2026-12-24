# ============================================================================================
# Main
# ============================================================================================
function Stop-WithError($Problem) {
    if ($Problem.Exception -is [OperationCanceledException]) { Write-Cancelled; exit 2 }
    Write-Status 'error' @{text=$Problem.Exception.Message}
    Write-Host $Problem.Exception.Message -ForegroundColor Red
    exit 1
}
function Show-Status {
    $s = Get-ObscuraState
    Write-Host "Obscura: $(Format-ObscuraState $s)"
    if ($s.State -ne 'connected') { return }
    Write-Host "Route: $(Get-LiveRoute $s) | $($s.Relay.country_code) -> $($s.Exit.country_code)"
    $hops = Get-HopHosts ([string]$s.Relay.id) ([string]$s.Exit.provider_id)
    if ($hops.entry -and $hops.entry -eq $hops.exit) { Write-Host "$($hops.entry) hosts both servers, so one company could see both ends. Avoid it with [3]." -ForegroundColor Yellow }
    if ($null -ne $hops.owned) { Write-Host "Exit server: $(if ($hops.owned) { 'owned by Mullvad' } else { 'rented by Mullvad' })$(if ($hops.exit) { ", hosted by $($hops.exit)" })$(if ($hops.ram) { ', RAM-only' })" }
}
function Get-ProfileNames { @(Get-ChildItem -LiteralPath $ProfileKey -File -Filter *.json | ForEach-Object BaseName | Sort-Object) }

$ObscuraInstalled = Test-ObscuraInstalled
$Admin = $ObscuraInstalled -and (Test-Elevated)
$Control = $Admin -and !$RankOnly
$connects = $ObscuraSetting -or $DnsAction -or $Status -or $Disconnect -or $Monitor -or $SpeedTest -or $NewEntry -or $ExitId -or $SameCity -or $CompareRoutes -or $ProfileName -or
    $BothHops -or $Action -or $RelayCountries -or $ExcludeRelays -or $EntryServer -or $ClearRelayFilter
try {
    if ($Monitor -and $StatusFile) { Invoke-Monitor; return }           # Reports what is wrong itself.
    if ($connects -and $RankOnly) { throw '-RankOnly does not connect, so it cannot be used with that option.' }
    if ($connects -and !$Control) { $null = Get-ObscuraStatus }     # Says what is missing.
    if ($Status) { Show-Status; return }
    if ($Disconnect) { Write-Status 'disconnecting'; Invoke-Disconnect; Write-Host 'Disconnected.' -ForegroundColor Green; Write-Status 'disconnected'; return }
    if ($Monitor) { Watch-Connection; return }
    if ($DnsAction) { Invoke-DnsAction $DnsAction $DnsSpec; return }
    if ($ObscuraSetting) { Invoke-ObscuraSetting $ObscuraSetting ([bool]$TurnOn); return }
    if ($FirewallAction) {
        if ($FirewallAction -eq 'reset') { Set-RelayPolicy (New-RelayPolicy '' ''); Save-LocalValue 'FirewallReport' '{"blocked":[],"addresses":[],"enabled":false}' }
        else { if ($FirewallAction -eq 'refresh') { Set-RelayPolicy (Read-RoutePolicy) }; Get-FirewallReport }
        $report = Read-LocalText 'FirewallReport' | ConvertFrom-Json
        Write-Status 'firewall' @{text="Firewall: $FirewallAction complete"; enabled=$report.enabled; count=@($report.addresses).Count}
        return
    }
    if ($LeakCheck -and $StatusFile -and (Get-ObscuraState).State -ne 'connected') { throw 'Connect first' }
    if ($SpeedTest) { Invoke-SpeedTest; return }
    if ($LeakCheck) { Invoke-LeakCheck; return }
    if ($NewEntry) { Write-Status 'start'; Invoke-NewEntry; return }

    $Policy = Read-NextPolicy
    $InheritedCountry = ''
    if ($Policy.strict -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName -and ($ExitId -or !$StrictCountries)) {
        # An unscoped recovery or direct selection must not silently move the strict pin.
        $InheritedCountry = $Policy.exitCountry
        if ($InheritedCountry -notmatch '^[a-z]{2}$') { throw 'Invalid saved strict country. Run hopscura -ClearRelayFilter.' }
        $StrictCountries = $true
        if ($Policy.split) { $SeparateCountries = $true }
    }
    if (!$RelayCountries -and !$ExcludeRelays -and !$EntryServer -and !$ClearRelayFilter -and !$BothHops -and !$ProfileName) {
        if ($Policy.split) { $SeparateCountries = $true }
        if ($Policy.strict) { $StrictCountries = $true }
    }
    if ($RelayCountries -or $ExcludeRelays -or $EntryServer) {
        if ($ClearRelayFilter) { throw 'Cannot clear and set entry server rules together.' }
        $Policy = New-RelayPolicy $RelayCountries $ExcludeRelays $EntryServer
    } elseif ($ClearRelayFilter) {
        $Policy = New-RelayPolicy '' ''
        if (!$Where -and !$ExitId) { Set-RelayPolicy $Policy; Write-Host 'Entry server rules cleared.'; return }
    }
    if ($ProfileName) { . Select-RouteProfile $ProfileName }

    $Origin = if ($CountryCode) { Get-CountryRegion $CountryCode } else { Get-WindowsCountry }
    if (!$Origin) { throw 'Could not work out your country. Run again with -CountryCode, e.g. -CountryCode US.' }
    $OriginCode = $Origin.TwoLetterISORegionName
    $country = $Origin.EnglishName
    Write-Host "Home country  $country ($OriginCode)  |  $(if ($CountryCode) { 'set with -CountryCode' } else { "from your $(if ($HomeGuessed) { 'language, because your time zone has no country' } else { 'time zone' }). Use -CountryCode to override." })" -ForegroundColor Cyan

    if ($ExitId) {
        if ($BothHops) { . Use-BothHopPolicy }
        Write-Status 'start'; Test-Cancel; Connect-ExitById $ExitId
        return
    }
    if ($BothHops -and !$Where) { $Where = 'International'; if (!$Action) { $Action = '1' } }
    if (($SameCity -or $CompareRoutes) -and !$Where) { $Where = 'International' }
    if ($Where) { Write-Status 'start'; Invoke-RankAndAct ($Where -eq 'Local') $Action; return }
    # Only rules were given: apply them, and keep the connection.
    if ($RelayCountries -or $ExcludeRelays -or $EntryServer) { Set-RelayPolicy $Policy; return }
} catch { Stop-WithError $_ }

while ($true) {
    $Admin = $ObscuraInstalled -and (Test-Elevated)
    $Control = $Admin -and !$RankOnly
    $current = $null
    $filters = @()
    if ($Filter.Owned) { $filters += 'Mullvad-owned' }
    if ($Filter.Provider) { $filters += "host $($Filter.Provider)" }
    if ($HostSet.Count) { $filters += "not at $(@($HostSet) -join ', ')" }
    $filters += "max $(if ($Filter.MaxPerCity) { $Filter.MaxPerCity } else { 'unlimited' }) per city"
    Write-Host "`n==================== HOPSCURA ====================" -ForegroundColor Cyan
    if ($Control) {
        try { $current = Get-ObscuraState; Show-Status } catch { Write-Host "Obscura: $($_.Exception.Message)" }
        $active = Read-RoutePolicy
        Write-Host "Entry server rules | allow: $($active.only) | exclude: $($active.exclude)$(if ($active.relay) { " | entry server: $($active.relay)" })$(if ($active.skip) { " | skipped for now: $($active.skip)" })"
        Write-Host '[R] Set entry server rules   [C] Clear them   [F] Check them'
        Write-Host '[S] Save profile   [P] Connect profile'
    } else { try { $null = Get-ObscuraStatus } catch { Write-Host "Ranking only. $($_.Exception.Message)" -ForegroundColor Yellow } }
    if ($Control) { try { Write-Host "DNS: $(Format-DnsState)" } catch { Write-Host "DNS: $($_.Exception.Message)" } }
    $label = if ($PrivacyMode) { 'Privacy Mode shortlist' } else { 'Fastest exits' }
    Write-Host "[1] $label in $country"
    Write-Host "[2] $label outside $country"
    Write-Host "[3] Server filters: $($filters -join ', ')"
    Write-Host "[M] Privacy Mode (no direct pings): $([bool]$PrivacyMode)"
    if ($Control) {
        Write-Host '[4] DNS: Control D, NextDNS, Quad9 and others, custom, pause'
        Write-Host '[5] Obscura settings: content blocking, experimental features'
        Write-Host '[6] Connect / disconnect'
        if ($current.State -eq 'connected') { Write-Host "[Y] Another server in $($current.Exit.city_name)   [E] New entry server, same exit   [T] Speed test" }
        Write-Host "[A] Connect both hops outside $country   [X] Connect excluding countries on both hops"
        Write-Host "[D] Different countries: $([bool]$SeparateCountries)   [G] Strict mode (disconnect on a wrong country): $([bool]$StrictCountries)"
        Write-Host '[B] Benchmark top three and connect   [H] Route history'
        Write-Host '[8] Watch the connection: latency through the tunnel every 20 s, Ctrl+C to stop'
    }
    Write-Host '[7] Leak check: do traffic and DNS go through the VPN?'
    $c = (Read-Choice '[Q] Quit').ToUpperInvariant()
    if ($c -eq 'Q') { return }
    if (!$Control -and $c -notin '1','2','3','7','M','') { Write-Warning 'That needs Obscura.'; continue }
    try {
        switch ($c) {
            '1' { Invoke-RankAndAct $true '' }
            '2' { Invoke-RankAndAct $false '' }
            '3' {
                Write-Host '[1] Mullvad-owned servers only   [2] Hosting company   [3] Max per city   [4] Clear all'
                switch (Read-Choice 'Choose') {
                    '1' { $Filter.Owned = !$Filter.Owned }
                    '2' {
                        Write-Host "Mullvad's hosting companies: $($HostNames -join ', ')"
                        $keep = Read-Choice 'Only these, e.g. M247,xtom (Enter for any)'
                        $never = Read-Choice 'Never these, e.g. DataPacket (Enter for none)'
                        $null = ConvertTo-HostSet $keep; $HostSet = ConvertTo-HostSet $never
                        $Filter.Provider = $keep; $ExcludeProvider = $never
                    }
                    '3' { $v = Read-Choice 'Max exits per city (0 = no limit)'; if ($v -match '^[0-9]{1,3}$') { $Filter.MaxPerCity = [int]$v } }
                    '4' { $Filter.Owned = $false; $Filter.Provider = ''; $Filter.MaxPerCity = 2; $ExcludeProvider = ''; $HostSet = ConvertTo-HostSet '' }
                }
            }
            '4' { Show-DnsMenu }
            '5' { Show-SettingsMenu }
            '6' {
                $s = Get-ObscuraState
                if ($s.State -eq 'disconnected') {
                    Set-ObscuraTunnel $s.LastExit $true
                    $now = Wait-ObscuraConnected $null
                    $null = Complete-Connection $now.Exit.id
                    Write-Host "Connected: $(Format-ObscuraState $now)" -ForegroundColor Green
                } else { Invoke-Disconnect; Write-Host 'Disconnected.' -ForegroundColor Green }
            }
            '7' { Invoke-LeakCheck }
            '8' { Watch-Connection }
            'M' { $PrivacyMode = !$PrivacyMode }
            'D' { $SeparateCountries = !$SeparateCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter = $true }
            'G' { $StrictCountries = !$StrictCountries; $Policy = Get-BasePolicy $Policy; $ClearRelayFilter = $true }
            'Y' { try { $SameCity = $true; Invoke-RankAndAct $false '1' } finally { $SameCity = $false } }
            'E' { Invoke-NewEntry }
            'T' { Invoke-SpeedTest }
            'B' { try { $CompareRoutes = $true; Invoke-RankAndAct $false 'T' } finally { $CompareRoutes = $false } }
            'H' { foreach ($kind in 'Benchmarks','RouteSamples') {
                Write-Host $kind
                $(if ($kind -eq 'Benchmarks') { Read-LocalList $kind | Select-Object -First 20 } else { Read-RouteSamples 20 }) | Format-Table @{n='When';e={[DateTimeOffset]::FromUnixTimeMilliseconds($_.time).LocalDateTime}},relay,entry,exit,country,ms,jitter,failed,attempts -AutoSize | Out-Host
            } }
            { $_ -in 'A','X' } {
                try {
                    $BothHops = if ($c -eq 'A') { 'Abroad' } else { 'Exclude' }
                    $AvoidCountries = if ($c -eq 'X') { Read-Choice 'Exclude from both hops (e.g. GB,US)' } else { '' }
                    Invoke-RankAndAct $false '1'
                } finally {
                    $BothHops = ''; $AvoidCountries = ''; $script:RelayReady = $false
                    $Policy = Read-NextPolicy
                }
            }
            'R' {
                $next = New-RelayPolicy (Read-Choice 'Allow only entry servers in these countries (DE,NL or blank)') (Read-Choice 'Never enter through these countries (GB,US or blank)') (Read-Choice 'Only this entry server (e.g. BRU-001, or blank)')
                if (!$next.only -and !$next.exclude -and !$next.relay) { throw 'Use C to clear the rules.' }
                Set-RelayPolicy $next
                $Policy = $next; $script:RelayReady = $false
            }
            'C' {
                $next = New-RelayPolicy '' ''
                Set-RelayPolicy $next
                $Policy = $next; $SeparateCountries = $false; $StrictCountries = $false; $script:RelayReady = $false
            }
            'F' { Get-FirewallReport }
            'S' { Save-RouteProfile }
            'P' {
                $names = Get-ProfileNames
                if (!$names.Count) { throw 'Save a profile with S first.' }
                Write-Host "Profiles: $($names -join ', ')"
                $name = Read-Choice 'Connect profile (replaces the entry server rules)'
                if ($name) {
                    $priorPrivacy = $PrivacyMode; $priorSplit = $SeparateCountries; $priorStrict = $StrictCountries; $priorFilter = $Filter
                    try {
                        . Select-RouteProfile $name
                        Invoke-RankAndAct ($Where -eq 'Local') $Action
                    } finally {
                        $ProfileName = ''; $ProfileDns = $null; $ClearRelayFilter = $false; $script:RelayReady = $false
                        $BothHops = ''; $AvoidCountries = ''; $EntryServer = ''; $Where = ''; $Action = ''
                        $PrivacyMode = $priorPrivacy; $SeparateCountries = $priorSplit; $StrictCountries = $priorStrict; $Filter = $priorFilter
                        $Policy = Read-NextPolicy
                        $IncludeSet = ConvertTo-CountrySet $ExitCountries 'Exits'
                        $ExcludeSet = ConvertTo-CountrySet $ExcludeCountries 'Excluded exits'
                        $HostSet = ConvertTo-HostSet $ExcludeProvider
                    }
                }
            }
        }
    } catch { Write-Warning $_.Exception.Message }
}
