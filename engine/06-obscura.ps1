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
    if ($Active) { Initialize-RelayFilter; Update-WireGuardKey }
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
        Test-Cancel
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
            if (($Policy.only -or $Policy.exclude -or $Policy.relay) -and !(Test-Relay $Policy $now.Relay)) {
                Set-ObscuraTunnel $null $false
                throw 'Obscura chose an unapproved or unknown first hop. Disconnect requested.'
            }
            return $now
        }
        if ($now.ConnectError) { $lastError = $now.ConnectError }
    } while ($clock.Elapsed.TotalSeconds -lt $Seconds)
    $target = if ($ExitId) { " to $ExitId" } else { '' }
    $hint = try { if (!(Get-ObscuraStatus).featureFlags.tcpTlsTunnel) { ' If this network restricts VPNs, turn on the TCP/TLS tunnel in Settings.' } } catch {}
    throw "Obscura did not connect$target within $Seconds s.$(if ($lastError) { " Last error: $lastError." })$hint"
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
    $again = $BothHops -or $SeparateCountries -or $StrictCountries -or $Policy.relay
    if ($again -or $Policy.only -or $Policy.exclude) {
        Initialize-RelayFilter
        $before = Get-ObscuraState
        # Asking Obscura for the current exit can leave its old first hop in place, also one that is no longer allowed.
        if ($before.State -eq 'connected' -and (($again -and $before.Exit.id -eq $ExitId) -or !(Test-Relay $Policy $before.Relay))) {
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
    [pscustomobject]@{Active=($s.State -ne 'disconnected'); Checked=$false; Selector=$selector; ExitId=$(if ($s.State -eq 'connected') { $s.Exit.id })}
}

function Restore-ObscuraTunnel($Saved) {
    $CancelFile = ''    # Cancelling is what brought us here. It must not stop this too.
    try {
        if ($Saved.Active) {
            # Strict mode looks the exit up first. That was done before the test, while the lists could still be read.
            $selector = if ($Saved.Checked) { @{exit=@{id=[string]$Saved.Selector.exit.id}} } else { $Saved.Selector }
            Set-ObscuraTunnel $selector $true -RankedExit:$Saved.Checked
            $s = Wait-ObscuraConnected $null
            Close-OutsideConnection
            Write-Host "Restored: $(Format-ObscuraState $s)" -ForegroundColor Green
        } else {
            Set-ObscuraTunnel $null $false
            Write-Host 'Restored: disconnected, as before.' -ForegroundColor Green
        }
    } catch { Write-Warning "Could not restore the previous connection: $($_.Exception.Message) Check Obscura." }
}

# The connection with its first-hop rules, which a new connection may replace.
function Save-Connection {
    $tunnel = Save-ObscuraTunnel
    $rules = Read-RoutePolicy
    $blocks = @(Get-RelayRuleAddresses)
    if ($rules.strict -and $tunnel.Active) {
        try { Assert-StrictExit $tunnel.Selector.exit.id $rules.exitCountry; $tunnel.Checked = $true } catch { Write-Verbose $_.Exception.Message }
    }
    [pscustomobject]@{Tunnel=$tunnel; Policy=$rules; Blocks=$blocks}
}

function Restore-Connection($Saved) {
    $Policy = $Saved.Policy
    # A problem with the firewall must not keep the VPN off. The first hop is still checked after connecting.
    try { Restore-RelayPolicy $Policy $Saved.Blocks }
    catch { Write-Warning "Could not restore your first-hop rules: $($_.Exception.Message)" }
    $script:RelayReady = $true
    Restore-ObscuraTunnel $Saved.Tunnel
}

function Invoke-ObscuraReconnect {
    $CancelFile = ''    # Stopping halfway would leave the VPN off.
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
    Initialize-RelayFilter
    Set-ObscuraTunnel $null $false
    Wait-ObscuraDisconnected
    Set-ObscuraTunnel $selector $true -RankedExit:([bool]$currentRules.strict)
    $s = Wait-ObscuraConnected $null
    Close-OutsideConnection
    Write-Host "Reconnected: $(Format-ObscuraState $s)" -ForegroundColor Green
    return $s
}

