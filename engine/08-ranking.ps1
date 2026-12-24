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

