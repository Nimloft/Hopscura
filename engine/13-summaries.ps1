# ============================================================================================
# What the PC remembers: a summary per day, and how each exit does at different times of day
# ============================================================================================
# Time counts only while Hopscura is watching. Nothing here leaves the PC.
$DayLimit = 35; $HourLimit = 240
function Get-DayPart([datetime]$When) { [int][math]::Floor($When.Hour/4) }

function New-Ledger { @{day=$null; seen=$null; last=''; samples=[Collections.Generic.List[object]]::new(); saved=[datetime]::MinValue} }
function New-Day([datetime]$Now) { @{d=$Now.ToString('yyyy-MM-dd'); up=0.0; off=0.0; drops=0; ms=0.0; n=0; fail=0; exits=@{}} }

# Once per monitor pass. $Expected: a Hopscura job is changing the connection, so losing it is not a drop.
function Add-Moment($Ledger,[datetime]$Now,[string]$State,[string]$Server,[bool]$Expected) {
    $passed = if ($Ledger.seen) { ($Now-$Ledger.seen).TotalSeconds } else { 0 }
    $Ledger.seen = $Now
    if ($Ledger.day -and $Ledger.day.d -ne $Now.ToString('yyyy-MM-dd')) { Save-Ledger $Ledger $Now }
    if (!$Ledger.day) { $Ledger.day = New-Day $Now }
    $day = $Ledger.day
    # A long gap means the PC slept. Nobody knows what happened then.
    if ($passed -gt 0 -and $passed -le 30) {
        if ($State -eq 'connected') { $day.up += $passed; if ($Server) { $day.exits[$Server] = $passed + [double]$day.exits[$Server] } }
        elseif ($State) { $day.off += $passed }
        # Obscura says "connecting" while it retries by itself, and "disconnected" when someone asked for it.
        if ($Ledger.last -eq 'connected' -and $State -eq 'connecting' -and !$Expected) { $day.drops++ }
    }
    $Ledger.last = $State
}

function Add-LedgerSample($Ledger,[string]$Server,$Ms,[datetime]$Now) {
    if (!$Ledger.day) { $Ledger.day = New-Day $Now }
    if ($null -eq $Ms) { $Ledger.day.fail++ } else { $Ledger.day.ms += $Ms; $Ledger.day.n++ }
    if ($Server) { $Ledger.samples.Add(@{x=$Server; b=(Get-DayPart $Now); ms=$Ms}) }
}

function Merge-Day($Days,$New) {
    $rows = @($Days | Where-Object { $_ -and [string]$_.d -match '\A\d{4}-\d\d-\d\d\z' })
    $old = $rows | Where-Object { $_.d -eq $New.d } | Select-Object -First 1
    $exits = @{}
    if ($old -and $old.exits) { foreach ($e in $old.exits.PSObject.Properties) { $exits[$e.Name] = [double]$e.Value } }
    foreach ($k in $New.exits.Keys) { $exits[$k] = [math]::Round([double]$exits[$k] + $New.exits[$k]) }
    $row = [ordered]@{d=$New.d}
    foreach ($k in 'up','off','drops','ms','n','fail') { $row[$k] = [math]::Round([double]$old.$k + $New[$k]) }
    $row.exits = $exits
    @([pscustomobject]$row) + @($rows | Where-Object { $_.d -ne $New.d }) | Sort-Object d -Descending | Select-Object -First $DayLimit
}

# A running average per exit and four-hour block. Old readings fade once there are 200.
function Merge-Hours($Hours,$Samples,[string]$Today) {
    $table = @{}
    foreach ($h in $Hours) { if ($h -and [string]$h.x -match '\A[a-z0-9-]{3,64}\z' -and [string]$h.b -match '\A[0-5]\z') { $table["$($h.x)|$($h.b)"] = @{x=[string]$h.x; b=[int]$h.b; n=[int]$h.n; ms=[double]$h.ms; f=[int]$h.f; t=[string]$h.t} } }
    foreach ($s in $Samples) {
        $k = "$($s.x)|$($s.b)"
        if (!$table[$k]) { $table[$k] = @{x=$s.x; b=$s.b; n=0; ms=0.0; f=0; t=$Today} }
        $h = $table[$k]; $h.t = $Today
        if ($null -eq $s.ms) { $h.f++ } else { $h.n = [math]::Min(200,$h.n+1); $h.ms = [math]::Round($h.ms + ($s.ms-$h.ms)/$h.n,2) }
    }
    $table.Values | ForEach-Object { [pscustomobject]$_ } | Sort-Object @{Expression='t';Descending=$true},@{Expression='n';Descending=$true} | Select-Object -First $HourLimit
}

function Save-Ledger($Ledger,[datetime]$Now) {
    if ($Ledger.day -and ($Ledger.day.up + $Ledger.day.off + $Ledger.day.n + $Ledger.day.fail) -gt 0) {
        Save-LocalValue 'Days' (ConvertTo-Json -InputObject @(Merge-Day @(Read-LocalList 'Days') $Ledger.day) -Compress -Depth 4)
    }
    if ($Ledger.samples.Count) {
        Save-LocalValue 'ExitHours' (ConvertTo-Json -InputObject @(Merge-Hours @(Read-LocalList 'ExitHours') $Ledger.samples $Now.ToString('yyyy-MM-dd')) -Compress)
        $Ledger.samples.Clear()
    }
    $Ledger.day = $null; $Ledger.saved = $Now
}

# Exit server -> what is known about this part of the day. Needs five minutes of readings from the last 30 days.
# "busy" means clearly slower now than the same exit usually is.
function Get-HourScores($Hours,[datetime]$Now) {
    $part = Get-DayPart $Now
    $since = $Now.AddDays(-30).ToString('yyyy-MM-dd')
    $scores = @{}
    foreach ($group in @($Hours | Where-Object { $_ -and $_.n -ge 15 -and [string]$_.t -ge $since } | Group-Object x)) {
        $now4 = $group.Group | Where-Object { $_.b -eq $part } | Select-Object -First 1
        if (!$now4) { continue }
        $rest = @($group.Group | Where-Object { $_.b -ne $part })
        $usual = if ($rest.Count) { ($rest | ForEach-Object { $_.n*$_.ms } | Measure-Object -Sum).Sum / ($rest | Measure-Object n -Sum).Sum }
        $scores[$group.Name] = @{ms=[double]$now4.ms; busy=($null -ne $usual -and $now4.ms -gt 1.3*$usual+10)}
    }
    return $scores
}

