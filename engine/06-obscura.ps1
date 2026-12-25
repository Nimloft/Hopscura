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

