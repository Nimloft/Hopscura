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
    if ($all.Count -ge 3) {
        $base = @(foreach ($v in $all) { if ($null -ne $v) { $v } })
        if ($base.Count -gt 3) { $base = $base[0..2] }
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

# Keeps the list at 40 without losing the first 3 that worked, the baseline. Failures among them go first.
function Limit-Samples($Samples) {
    if ($Samples.Count -le 40) { return }
    $drop = 3
    foreach ($i in 0..2) { if ($null -eq $Samples[$i]) { $drop = $i; break } }
    $Samples.RemoveAt($drop)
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
    $options = $null; $accountTry = [datetime]::MinValue; $dnsInfo = $null; $dnsBlock = $null; $dnsStamp = $null; $dnsRead = [datetime]::MinValue
    $interval = 20      # seconds between latency samples
    $samples = [Collections.Generic.List[object]]::new()
    $exitId = $null; $lastMs = $null; $health = 'ok'; $lastLine = ''
    $lastSample = [datetime]::MinValue; $lastSwitch = [datetime]::MinValue
    $auto = New-Automation; $ledger = New-Ledger; $kill = 'off'; $killError = ''; $moved = $null; $noted = @{}
    $port = $null; $portTries = 0; $portSince = [datetime]::MinValue; $inJob = $false; $lanSeen = $true; $wasUp = $null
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
            } catch { $recentRoutes=@(); $recentBenchmarks=@() }
            $lastNetworkPoll = Get-Date
            try {
                $seen = Get-NetworkName
                $binding = Get-NetworkBinding $seen @(Read-LocalList 'Networks')
                $networkError = ''
                if (!$seen -or !$binding) { $handled = '' }
                elseif ($seen -ceq $network -and $handled -cne "$seen|$binding") {
                    if (Request-NetworkProfile $binding $seen) { $handled = "$seen|$binding" }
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
                $samples.Add($ms)
                Limit-Samples $samples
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
                    Add-RouteSample (New-RouteSample $s (,$lastMs))
                    Add-LedgerSample $ledger $data.server $lastMs (Get-Date)
                } catch { $data.historyError = $_.Exception.Message }
            }
        }
        # The port is only in Obscura's log, which can be a moment behind. Look a few times after connecting, then stop.
        if ($exitId -and $HeartbeatFile -and !$inJob -and $portTries -gt 0) {
            $portTries--
            if (!$portTries -and !$port) { $portSince = [datetime]::MinValue }
            try { $race = Get-LastRelayRace $portSince; if ($race -and $race.Port -and $race.Chosen -eq $lastRelay) { $port = $race.Port; $portTries = 0 } } catch {}
        }
        if ($exitId -and $port) { $data.port = $port }
        if ($polled -and $s -and !$jobRunning) {
            try { Update-WireGuardKey -Idle } catch {}
            # Follows the PC to another network, and clears up after a connection that ended elsewhere.
            $lanOn = Get-LanAccess
            if ($lanOn -or $lanSeen) { try { Sync-LanRoutes ($s.State -eq 'connected'); $lanSeen = $lanOn } catch { $data.lanError = $_.Exception.Message } }
        }
        if ($HeartbeatFile) {
            $clock = Get-Date
            try {
                Add-Moment $ledger $clock $(if ($s) { $s.State } else { '' }) ([string]$data.server) ($jobRunning -or $blockedReason)
                if (($clock-$ledger.saved).TotalSeconds -ge 60) { Save-Ledger $ledger $clock }
            } catch { $data.historyError = $_.Exception.Message }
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
                        if (!$binding) { Update-NetworkGuard $auto $network $s }
                    }
                    Update-AppProfile $auto $s $bits $clock
                    Update-Rotation $auto $s $bits $clock
                } catch { $data.autoError = $_.Exception.Message }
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
        Start-Sleep -Seconds 1
    }
}

