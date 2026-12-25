# ============================================================================================
# Connect to one exit by its Obscura id (the Stream Deck dial picks exits this way)
# ============================================================================================
function Connect-ExitById([string]$Id) {
    if ($Id -notmatch '^[a-z0-9][a-z0-9-]{2,63}$') { throw "'$Id' is not an Obscura exit id, e.g. mullvad-nl-ams-wg-005." }
    Start-ListDownload @("$ObscuraApi/exits2"; if ($HostSet.Count -or $Filter.Owned) { $MullvadApi })
    $x = @((Read-Catalog "$ObscuraApi/exits2" 'exits').exits) | Where-Object { $_.id -eq $Id } | Select-Object -First 1
    if (!$x) { throw "Obscura has no exit $Id." }
    $code = ([string]$x.country_code).ToUpperInvariant()
    if ($InheritedCountry -and $code -ne $InheritedCountry) {
        throw "Strict mode blocked exit outside $InheritedCountry. Choose a new route first."
    }
    if ($code -notmatch '^[A-Z]{2}$' -or ($IncludeSet.Count -and !$IncludeSet.Contains($code)) -or $ExcludeSet.Contains($code) -or
        (($ProfileName -or $Where) -and !$BothHops -and !$IncludeSet.Count -and (($code -eq $OriginCode) -ne ($Where -eq 'Local')))) {
        throw 'Selected exit does not match the route. Refresh the picker.'
    }
    if ($HostSet.Count -or $Filter.Owned) {
        $servers = (Read-Catalog $MullvadApi 'mullvad').wireguard.relays
        Assert-KnownHost $HostSet $servers
        $server = $servers | Where-Object { $_.hostname -eq $x.provider_id } | Select-Object -First 1
        if ($Filter.Owned -and !$server.owned) { throw 'Mullvad does not own the server of that exit, and your settings allow only servers it owns.' }
        $hosted = [string]$server.provider
        if ($HostSet.Count -and (!$hosted -or $HostSet.Contains($hosted))) { throw "That exit is at $(if ($hosted) { $hosted } else { 'an unknown hosting company' }), and your settings avoid $(@($HostSet) -join ', ')." }
    }
    Invoke-ConnectExit ([pscustomobject]@{Total=$null; Exit=[pscustomobject]@{ID=[string]$x.id; Server=[string]$x.provider_id
        City=[string]$x.city_name; Code=([string]$x.country_code).ToUpperInvariant()}})
}

# ============================================================================================
# Automation: untrusted networks, profiles per program, schedules. The monitor runs these.
# ============================================================================================
# Settings live in the user's own registry key, so they are treated as untrusted. They can only pick a saved profile
# or a listed DNS provider, and every job still goes through the checks in run.ps1.
$ProfilePattern = '\A[A-Za-z0-9_-]{1,32}\z'

function Read-LocalText([string]$Name) { ([string](Get-ItemProperty -LiteralPath $SettingsKey -Name $Name -ErrorAction SilentlyContinue).$Name).Trim('"') }
function Get-RunningApps { @([Diagnostics.Process]::GetProcesses() | ForEach-Object { $_.ProcessName; $_.Dispose() }) }
function New-ConnectJob([string]$Name) {
    if ($Name) { return @{action='connect'; profile=$Name} }
    return @{action='connect'; where='International'; privacyMode=$true}
}

function Get-LastProfile {
    $name = Resolve-ProfileName (Read-LocalText 'LastProfile')
    if ($name -match $ProfilePattern -and (Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue)) { return $name }
    return ''
}

# The first rule whose program is running. The order in the list is the priority.
function Get-AppRule($Rules,$Running) {
    foreach ($rule in $Rules) {
        if ([string]$rule.app -match '\A[^\\/:*?"<>|]{1,100}\.exe\z' -and [string]$rule.profile -match $ProfilePattern -and
            ([string]$rule.app -replace '\.exe\z','') -in $Running) { return $rule }
    }
}

# The schedule to run now. One missed by more than 10 minutes, because the PC slept, waits for its next day.
function Get-DueSchedule($Items,[datetime]$Now,$Done) {
    foreach ($item in $Items) {
        if ($item.on -eq $false -or [string]$item.id -notmatch '\A[a-z0-9]{1,16}\z' -or [string]$item.time -notmatch '\A([01][0-9]|2[0-3]):[0-5][0-9]\z' -or
            [string]$item.days -notmatch '\A[01]{7}\z') { continue }
        if ($item.kind -eq 'connect') { if ($item.profile -and [string]$item.profile -notmatch $ProfilePattern) { continue } }
        elseif ($item.kind -ne 'dns' -or $item.provider -eq 'network' -or [string]$item.provider -notmatch '\A[a-z0-9-]{3,40}\z') { continue }
        foreach ($day in $Now.Date,$Now.Date.AddDays(-1)) {
            $at = $day + [TimeSpan]::Parse($item.time)
            $late = ($Now-$at).TotalMinutes
            if ($late -lt 0 -or $late -ge 10 -or $item.days[([int]$day.DayOfWeek + 6) % 7] -ne '1') { continue }
            $stamp = $at.ToString('yyyy-MM-dd HH:mm')
            if ($Done.([string]$item.id) -ne $stamp) { return [pscustomobject]@{Item=$item; Stamp=$stamp} }
        }
    }
}

# What this connection was made for, so automation does not reconnect to something already in use.
# The profile this connection was made with. The one chosen last if it was made without, or somewhere else.
function Get-UsedProfile($State) {
    $active = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
    $name = Resolve-ProfileName $active.profile
    if ($active -and $active.exit -ceq [string]$State.Exit.id -and $name -match $ProfilePattern -and
        (Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue)) { return $name }
    return Get-LastProfile
}
function Test-ActiveProfile([string]$Name,$State) {
    $active = try { Read-LocalText 'ActiveProfile' | ConvertFrom-Json } catch {}
    return [bool]($active -and $State.State -eq 'connected' -and $active.exit -eq $State.Exit.id -and (Resolve-ProfileName $active.profile) -eq (Resolve-ProfileName $Name))
}

# After every successful connection. Returns a kill switch problem, or nothing.
function Complete-Connection([string]$Id) {
    $script:KeyFresh = $false
    try { Sync-LanRoutes $true } catch { Write-Warning "Local network access: $($_.Exception.Message)" }
    Close-OutsideConnection
    try { Save-LocalValue 'ActiveProfile' (ConvertTo-Json @{exit=$Id; profile=(Resolve-ProfileName $ProfileName); hosts=(@($HostSet | Where-Object { $_ }) -join ','); owned=[bool]$Filter.Owned} -Compress) } catch {}
    return Use-KillSwitch
}

# True while a Hopscura job runs, and for 15 seconds after it. -Now leaves out those seconds.
function Test-JobRunning([switch]$Now) {
    try {
        $job = [IO.File]::ReadAllText((Join-Path $env:LOCALAPPDATA 'Hopscura\run.json')) | ConvertFrom-Json
        $time = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
        if ($job.done) { return !$Now -and [math]::Abs($time-$job.done) -lt 15000 }
        return $time-$job.time -lt 1200000 -and [bool](Get-Process -Id $job.pid -ErrorAction SilentlyContinue)
    } catch { return $false }
}

function New-Automation { @{running=@(); runningAt=[datetime]::MinValue; note=''; noteAt=0; offer=$null; app=''; back=$null; pending=$null; quiet=0; guard=''; guardTry=$null
    exit=''; since=[datetime]::MinValue; flow=1e6; lull=0; hold=[datetime]::MinValue; rotateAt=$null} }
function Set-AutomationNote($Auto,[string]$Text) { $Auto.note = $Text; $Auto.noteAt = [DateTimeOffset]::Now.ToUnixTimeMilliseconds() }

# How the last task ended. Its status is beside the monitor's own.
function Get-LastRun { try { [IO.File]::ReadAllText([IO.Path]::Combine([IO.Path]::GetDirectoryName($StatusFile),'status.json')) | ConvertFrom-Json } catch {} }

# On joining a network that is not trusted, connect once. Disconnecting or cancelling by hand afterwards is respected.
# A task that failed is tried again after 1, 2, 5 and 10 minutes: a hotel's sign-in page can block everything at first.
# -Service is 'stopped' when Obscura's service is and connecting starts it.
# -Binding is the profile linked to this network. The link asks for the first connection itself, and only the tries after it come from here.
function Update-NetworkGuard($Auto,[string]$Network,$State,[string]$Service,[datetime]$Now = (Get-Date),[string]$Binding) {
    if ((Read-LocalText 'NetworkGuard') -ne '1' -or !$Network -or
        $Network -cin @(Read-LocalList 'TrustedNetworks' | ForEach-Object { [string]$_ })) { $Auto.guard = ''; $Auto.guardTry = $null; return }
    if ($Auto.guard -ceq $Network) { return }
    if (!$Auto.guardTry -or $Auto.guardTry.network -cne $Network) { $Auto.guardTry = @{network=$Network; count=0; sent=0L; next=[datetime]::MinValue; silent=0} }
    $try = $Auto.guardTry
    if ($State.State -eq 'connected') { $Auto.guard = $Network; return }
    if (!$try.count -and $Binding) { $try.count = 1; $try.sent = [DateTimeOffset]::Now.ToUnixTimeMilliseconds(); $try.next = $Now.AddMinutes(1); return }
    if ($try.count) {
        # Obscura keeps trying by itself now, until somebody stops it.
        if ($State.State -eq 'connecting') { $Auto.guard = $Network; return }
        $last = Get-LastRun
        if ($last.time -ge $try.sent -and $last.stage -in 'connected','disconnected','cancelled') { $Auto.guard = $Network; return }
        if ($Now -lt $try.next) { return }
        if ($try.count -ge 5) {
            $Auto.guard = $Network
            Set-AutomationNote $Auto 'This network is not trusted, but connecting failed five times. You are not protected.'
            return
        }
    }
    if (!$State -and $Service -ne 'stopped') {
        # It can be silent for a moment while it starts.
        if (++$try.silent -eq 3) { Set-AutomationNote $Auto 'This network is not trusted, but Obscura does not answer. You are not protected.' }
        return
    }
    if ($State -and $State.State -ne 'disconnected') { return }
    $sent = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    if (Send-Request ((New-ConnectJob $(if ($Binding) { Resolve-ProfileName $Binding } else { Get-LastProfile })) + @{why='guard'})) {
        $try.sent = $sent
        $try.next = $Now.AddMinutes(@(1,2,5,10,1)[$try.count++])
        Set-AutomationNote $Auto "$(if ($try.count -gt 1) { 'Trying again to connect' } else { 'Connecting' }) because this network is not trusted."
    }
}

# A rule asks first, unless it is set to switch by itself. Switching drops the connection for a moment, so an automatic
# one waits for five quiet seconds. It gives up after two minutes instead of interrupting a download.
function Update-AppProfile($Auto,$State,$Bits,[datetime]$Now) {
    # Follow a rename at once. Another profile may take the old name before the program closes.
    if ($Auto.back) { $Auto.back = Resolve-ProfileName $Auto.back }
    if ($Auto.pending) { $Auto.pending.profile = Resolve-ProfileName $Auto.pending.profile }
    $rules = @(Read-LocalList 'AppProfiles')
    if ($rules.Count -and ($Now-$Auto.runningAt).TotalSeconds -ge 5) { $Auto.running = Get-RunningApps; $Auto.runningAt = $Now }
    $rule = if ($rules.Count) { Get-AppRule $rules $Auto.running }
    $app = if ($rule) { [string]$rule.app } else { '' }
    if ($app -cne $Auto.app) {
        $Auto.pending = $null; $Auto.offer = $null
        if ($State.State -eq 'connected') {
            if ($rule) {
                if ($null -eq $Auto.back) { $Auto.back = Get-UsedProfile $State }
                $Auto.pending = @{profile=[string]$rule.profile; app=$app; auto=($rule.auto -eq $true); opened=$true}
            } elseif ($null -ne $Auto.back) {
                $old = $rules | Where-Object { $_.app -ceq $Auto.app } | Select-Object -First 1
                # Only undo a switch that happened and is still in use.
                if ($old -and (Test-ActiveProfile ([string]$old.profile) $State)) {
                    $Auto.pending = @{profile=$Auto.back; app=$Auto.app; auto=($old.auto -eq $true); opened=$false}
                }
                $Auto.back = $null
            }
        } elseif (!$rule) { $Auto.back = $null }
        $Auto.app = $app; $Auto.quiet = 0
        if ($Auto.pending) {
            if (Test-ActiveProfile $Auto.pending.profile $State) { $Auto.pending = $null }
            else { $Auto.pending.at = $Now; $Auto.pending.id = [guid]::NewGuid().ToString('N') }
        }
    }
    $p = $Auto.pending
    if (!$p) { $Auto.offer = $null; return }
    if ($State.State -ne 'connected' -or ($Now-$p.at).TotalSeconds -gt $(if ($p.auto) { 120 } else { 300 })) {
        if ($p.auto) { Set-AutomationNote $Auto "Did not switch for $($p.app): the connection stayed busy." }
        $Auto.pending = $null; $Auto.offer = $null
        return
    }
    $go = $false
    if ($p.auto) {
        $Auto.quiet = if ($null -ne $Bits -and $Bits -lt 1e6) { $Auto.quiet + 1 } else { 0 }
        $go = $Auto.quiet -ge 5
    } else {
        $Auto.offer = @{id=$p.id; app=$p.app; profile=$p.profile; opened=$p.opened}
        $answer = Read-LocalText 'AppAnswer'
        if ($answer -eq "$($p.id) no") { $Auto.pending = $null; $Auto.offer = $null; return }
        $go = $answer -eq "$($p.id) yes"
    }
    if ($go -and (Send-Request ((New-ConnectJob $p.profile) + @{why=$(if ($p.opened) { 'program' } else { 'programend' })}))) {
        Set-AutomationNote $Auto "$(if ($p.opened) { 'Switching for' } else { 'Switching back after' }) $($p.app)."
        $Auto.pending = $null; $Auto.offer = $null
    }
}

# A new exit every few hours, within the same profile. Moving drops the connection, so it waits until almost nothing has
# been moving for over a minute. A call or a game uses more than this. $Auto.flow is a running average in bits a second.
# Background traffic comes in bursts and can keep that average up all day. So a move that is half an hour late takes
# eight quiet seconds in a row instead. Calls, games and downloads rarely leave a gap like that.
function Update-Rotation($Auto,$State,$Bits,[datetime]$Now) {
    $hours = 0
    $null = [int]::TryParse((Read-LocalText 'RotateHours'),[ref]$hours)
    $Auto.rotateAt = $null
    if ($hours -lt 1 -or $hours -gt 24 -or $State.State -ne 'connected') { $Auto.exit = ''; $Auto.flow = 1e6; $Auto.lull = 0; return }
    $id = [string]$State.Exit.id
    if ($Auto.exit -cne $id) {
        # The time survives restarting the app, but not a night with the PC off.
        $saved = try { Read-LocalText 'RotateFrom' | ConvertFrom-Json } catch {}
        $ms = [DateTimeOffset]::new($Now).ToUnixTimeMilliseconds()
        $age = if ($saved -and $saved.exit -ceq $id) { $ms - [long]$saved.time } else { -1 }
        $Auto.exit = $id; $Auto.flow = 1e6; $Auto.lull = 0
        if ($age -ge 0 -and $age -le ($hours+2)*3600000) { $Auto.since = $Now.AddMilliseconds(-$age) }
        else { $Auto.since = $Now; Save-LocalValue 'RotateFrom' (ConvertTo-Json @{exit=$id; time=$ms} -Compress) }
    }
    if ($null -ne $Bits) { $Auto.flow = 0.967*$Auto.flow + 0.033*$Bits }
    $Auto.lull = if ($null -ne $Bits -and $Bits -lt 64000) { $Auto.lull + 1 } else { 0 }
    $due = $Auto.since.AddHours($hours)
    $Auto.rotateAt = [DateTimeOffset]::new($due).ToUnixTimeMilliseconds()
    # A program with its own profile is open, or a question about one is waiting.
    if ($Now -lt $due -or $Now -lt $Auto.hold -or $Auto.app -or $Auto.pending) { return }
    if ($Auto.flow -gt 64000 -and ($Now -lt $due.AddMinutes(30) -or $Auto.lull -lt 8)) { return }
    if (Send-Request ((New-ConnectJob (Get-UsedProfile $State)) + @{newExit=$true; why='rotate'; about="$hours"})) {
        $Auto.hold = $Now.AddMinutes(30)
        Set-AutomationNote $Auto 'Moving to a new exit, as set under Automation.'
    }
}

function Update-Schedule($Auto,$State,$Dns,[datetime]$Now) {
    $items = @(Read-LocalList 'Schedules')
    if (!$items.Count) { return }
    $done = try { Read-LocalText 'ScheduleRuns' | ConvertFrom-Json } catch {}
    $due = Get-DueSchedule $items $Now $done
    if (!$due) { return }
    $item = $due.Item
    $skip = $false
    if ($item.kind -eq 'connect') {
        $skip = Test-ActiveProfile ([string]$item.profile) $State
        $job = (New-ConnectJob ([string]$item.profile)) + @{why='schedule'; about=[string]$item.time}
        $text = "Scheduled for $($item.time): connecting$(if ($item.profile) { " with $($item.profile)" })."
    } else {
        $skip = $Dns -and $Dns.provider -eq $item.provider
        $job = @{action='dns'; mode='set'; provider=[string]$item.provider; why='schedule'; about=[string]$item.time}
        $text = "Scheduled for $($item.time): changing DNS."
    }
    if (!$skip) { if (!(Send-Request $job)) { return }; Set-AutomationNote $Auto $text }
    # Keep only schedules that still exist.
    $runs = @{}
    foreach ($known in $items) { $id = [string]$known.id; if ($id -and $done.$id) { $runs[$id] = $done.$id } }
    $runs[[string]$item.id] = $due.Stamp
    Save-LocalValue 'ScheduleRuns' (ConvertTo-Json $runs -Compress)
}

