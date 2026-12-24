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

