# ============================================================================================
# Obscura's own relay measurements, from the service log
# ============================================================================================
# Each connect, the service races every relay and logs "relay X port P min rtt is Nms", then "selected relay".
function Get-LastRelayRace([datetime]$Since = [datetime]::MinValue) {
    $toTime = { param($Text) [datetime]::Parse($Text,[Globalization.CultureInfo]::InvariantCulture).ToLocalTime() }
    try {
        if (!(Test-Path -LiteralPath $ServiceLog)) { return }
        $stream = [IO.FileStream]::new($ServiceLog,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]'ReadWrite,Delete')
        try {
            # The log grows to 10 MB. Read it from the end, 1 MB at a time, and stop once the whole race is there.
            $text = ''; $start = $stream.Length; $found = $false
            while ($start -gt 0) {
                $size = [int][math]::Min(1MB,$start); $start -= $size
                $null = $stream.Seek($start,[IO.SeekOrigin]::Begin)
                $text = [Text.Encoding]::GetEncoding(28591).GetString((Read-PipeBytes $stream $size)) + $text
                $at = $text.LastIndexOf('"message_id":"Xdbn2PYb"',[StringComparison]::Ordinal)
                if ($at -ge 0) {
                    $found = $true
                    if ($text.LastIndexOf('"message_id":"eech6Ier"',$at,[StringComparison]::Ordinal) -ge 0) { break }
                } else {
                    # Everything before this is older still.
                    if ($text -match '"timestamp":"([^"]+)"' -and (& $toTime $Matches[1]) -lt $Since) { return }
                    $cut = $text.IndexOf([char]10)       # The first line may be cut in half. Keep that half for the next round.
                    if ($cut -ge 0) { $text = $text.Substring(0,$cut) }
                }
            }
        } finally { $stream.Dispose() }
    } catch { return }
    if (!$found) { return }
    $lines = $text -split "`n"
    for ($i = $lines.Count-1; $i -ge 0; $i--) {
        if ($lines[$i] -notmatch '"message_id":"Xdbn2PYb"') { continue }
        $time = [datetime]::MinValue
        if ($lines[$i] -match '"timestamp":"([^"]+)"') { $time = & $toTime $Matches[1] }
        if ($time -lt $Since) { return }
        $chosen = if ($lines[$i] -match '"relay\.id":"([^"]+)"') { $Matches[1] }
        $port = if ($lines[$i] -match '"relay\.port":"?(\d{1,5})\b') { [int]$Matches[1] }
        $rtt = @{}
        for ($j = $i-1; $j -ge 0; $j--) {
            if ($lines[$j] -match '"message_id":"eech6Ier"') { break }
            if ($lines[$j] -match 'relay (\S+) port \d+ min rtt is (\d+)ms') {
                $id = $Matches[1]; $ms = [int]$Matches[2]
                if (!$rtt.ContainsKey($id) -or $ms -lt $rtt[$id]) { $rtt[$id] = $ms }
            }
        }
        $list = @($rtt.GetEnumerator() | Sort-Object Value,Name | ForEach-Object { [pscustomobject]@{Relay=$_.Name; Ms=$_.Value} })
        return [pscustomobject]@{Chosen=$chosen; Port=$port; Time=$time; Relays=$list}
    }
}

# What Obscura measured to each entry server, for the list in the app. Servers it was not allowed to use keep their last time.
function Save-EntryTimings($Race) {
    $rows = @($Race.Relays | Where-Object { $_ -and [string]$_.Relay -match '\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z' })
    if (!$rows.Count) { return }
    $time = ([DateTimeOffset]$Race.Time).ToUnixTimeMilliseconds()
    $new = @($rows | ForEach-Object { @{id=[string]$_.Relay; ms=[int]$_.Ms; t=$time} })
    $old = @(Read-LocalList 'EntryTimings' | Where-Object { $_ -and [string]$_.id -notin $rows.Relay -and $time-[long]$_.t -lt 604800000 })
    Save-LocalValue 'EntryTimings' (ConvertTo-Json -InputObject @($new + $old | Select-Object -First 150) -Compress)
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

function Get-Mbps([double]$Bytes,[double]$Seconds) {
    if ($Bytes -le 0 -or $Seconds -le 0) { return }
    $rate = $Bytes*8/1e6/$Seconds
    return [math]::Round($rate,$(if ($rate -lt 10) { 1 } else { 0 }))
}

# curl's "bytes start end". A transfer cut off by the time limit (28) still says how fast it was.
function Read-CurlRate([int]$Code,$Text) {
    $n = @(([string]$Text).Trim() -split ' ' | ForEach-Object { $v = 0.0; if ([double]::TryParse($_,'Float',[Globalization.CultureInfo]::InvariantCulture,[ref]$v)) { $v } })
    if ($Code -notin 0,28 -or $n.Count -ne 3) { return }
    return Get-Mbps $n[0] ($n[2]-$n[1])
}

# Download from Cloudflare's speed test through the tunnel. Returns Mbps, without counting the time to connect.
function Read-TunnelSpeed([string]$Source,[int]$MB) {
    $bytes = [int64]$MB * 1000000
    $out = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 5 --max-time 30 -o NUL --write-out '%{size_download} %{time_starttransfer} %{time_total}' "https://speed.cloudflare.com/__down?bytes=$bytes"
    return Read-CurlRate $LASTEXITCODE $out
}

function Read-TunnelUpload([string]$Source,[int]$MB) {
    $file = [IO.Path]::GetTempFileName()
    try {
        $data = New-Object byte[] ($MB*1000000); (New-Object Random).NextBytes($data); [IO.File]::WriteAllBytes($file,$data)
        $out = & "$env:SystemRoot\System32\curl.exe" -q -4 --silent --fail --noproxy '*' --interface $Source --connect-timeout 5 --max-time 30 -H 'Expect:' -H 'Content-Type: application/octet-stream' --data-binary "@$file" -o NUL --write-out '%{size_upload} %{time_pretransfer} %{time_total}' 'https://speed.cloudflare.com/__up'
        return Read-CurlRate $LASTEXITCODE $out
    } finally { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
}

# The current exit, without reconnecting.
function Invoke-SpeedTest {
    $state = Get-ObscuraState
    if ($state.State -ne 'connected') { throw 'Connect first' }
    $source = Get-TunnelSource
    $where = @{server=[string]$state.Exit.provider_id; city=[string]$state.Exit.city_name}
    Write-Status 'speedtest' ($where + @{step='latency'})
    $got = @(foreach ($i in 1..6) { Test-Cancel; $s = Read-TunnelSample $source; if ($i -gt 1) { if ($s) { $s.Ms } else { $null } } })
    Write-Status 'speedtest' ($where + @{step='download'}); Test-Cancel
    $down = Read-TunnelSpeed $source 25
    Write-Status 'speedtest' ($where + @{step='upload'}); Test-Cancel
    $up = Read-TunnelUpload $source 10
    $after = Get-ObscuraState
    if ($after.State -ne 'connected' -or $after.Exit.id -ne $state.Exit.id) { throw 'The connection changed during the test. Try again.' }
    if ($null -eq $down -and $null -eq $up) { throw 'The speed test server did not answer. It may be refusing this exit.' }
    $sample = New-RouteSample $state $got
    $sample | Add-Member -NotePropertyMembers @{down=$down; up=$up}
    Add-Benchmark $sample
    $text = "$($where.server): $(if ($null -ne $down) { "$down Mbps down" } else { 'download failed' }), $(if ($null -ne $up) { "$up Mbps up" } else { 'upload failed' })"
    Write-Host $text -ForegroundColor Green
    Write-Status 'speed' ($where + @{down=$down; up=$up; ms=$sample.ms; text=$text})
}

