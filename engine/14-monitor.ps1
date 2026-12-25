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

