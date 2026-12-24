# Hopscura for Stream Deck: runs elevated, started by the scheduled tasks that setup.ps1 registers.
# Helper version: 1.5.0
# The app and the plugin both install this file, and neither replaces a newer version. So a newer helper
# must keep accepting the requests older versions send.
# Installed to C:\ProgramData\Hopscura, which only Administrators can change.
#   "Hopscura"          run.ps1           one run: reads request.json, accepts only the fixed choices below
#   "Hopscura Monitor"  run.ps1 -Monitor  reports Obscura's state and latency while the plugin is running
param([switch]$Monitor)
# First of all, before any command loads a module: only Windows' own folders, never what the user's settings point to.
$env:PSModulePath = "$PSHOME\Modules;$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\Modules"
$env:SystemRoot = [IO.Path]::GetDirectoryName([Environment]::SystemDirectory); $env:windir = $env:SystemRoot
$env:ProgramData = [Environment]::GetFolderPath('CommonApplicationData')
$ErrorActionPreference = 'Stop'
$data = Join-Path $env:LOCALAPPDATA 'Hopscura'
$status = Join-Path $data 'status.json'
$null = New-Item -ItemType Directory -Force -Path $data
$tool = [ScriptBlock]::Create([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Hopscura.cmd')))
# From the same locked file.
foreach ($name in 'Write-WholeFile','Get-ErrorPlace') {
    . ([ScriptBlock]::Create($tool.Ast.Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name },$true).Extent.Text))
}

if ($Monitor) {
    # Stops by itself when the plugin stops touching heartbeat (Stream Deck closed).
    & $tool -Monitor -StatusFile (Join-Path $data 'state.json') -HeartbeatFile (Join-Path $data 'heartbeat') *> $null
    return
}

$requestFile = Join-Path $data 'request.json'
$cancelFile = Join-Path $data 'cancel'
function Set-Status([string]$Stage,[string]$Text) {
    $json = ConvertTo-Json @{stage=$Stage; text=$Text; time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()} -Compress
    try { Write-WholeFile $status $json } catch {}
}
# The plugin follows this process id to know when the run has ended, whatever the Windows language.
$runFile = Join-Path $data 'run.json'
$runInfo = @{pid=$PID; time=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()}
Write-WholeFile $runFile (ConvertTo-Json $runInfo -Compress)
# Drop a cancel left by an earlier run, but keep one made while this run was starting.
if ([IO.File]::Exists($cancelFile) -and [IO.File]::GetLastWriteTimeUtc($cancelFile) -lt [IO.File]::GetLastWriteTimeUtc($requestFile)) {
    Remove-Item -LiteralPath $cancelFile -Force -ErrorAction SilentlyContinue
}
# Steps, times and error codes, safe to share. Write-RunLog in Hopscura.cmd says what may go in.
$logFile = Join-Path $data 'last-run.log'
$version = [regex]::Match([IO.File]::ReadAllText($PSCommandPath),'(?m)^# Helper version: ([0-9.]+)').Groups[1].Value
try { [IO.File]::WriteAllText($logFile,"Hopscura $version`r`n") } catch {}
$Error.Clear()
try {
    if (!(Test-Path -LiteralPath $requestFile)) { throw 'No request from the Stream Deck key.' }
    $request = Get-Content -LiteralPath $requestFile -Raw | ConvertFrom-Json
    Remove-Item -LiteralPath $requestFile -Force
    $action = [string]$request.action
    # The app may not have started this one, and shows what it does.
    if ($action -match '\A[A-Za-z]{1,16}\z') { $runInfo.action = $action; Write-WholeFile $runFile (ConvertTo-Json $runInfo -Compress) }
    if ($action -cin 'connect','connectExit','disconnect','entry','firewall','dns','killswitch','obscura','privacy','speed') { try { [IO.File]::AppendAllText($logFile,"action $action`r`n") } catch {} }
    if ($request.origin -eq 'desktop') { $env:HOPSCURA_DESKTOP='1' }
    $common = @{StatusFile=$status; CancelFile=$cancelFile; LogFile=$logFile}
    if ($action -in 'connect','connectExit') {
        $profile = [string]$request.profile
        if ($profile) {
            if ($profile -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid profile name.' }
            $common.ProfileName = $profile
        } else {
            if ($action -eq 'connectExit') {
                if ($request.where) {
                    if ($request.where -notin 'Local','International') { throw 'Unknown exit region.' }
                    $common.Where = [string]$request.where
                }
                foreach ($field in 'countries','exclude') {
                    $codes = [string]$request.$field
                    if (!$codes) { continue }
                    if ($codes -notmatch '^[A-Za-z]{2}(,[A-Za-z]{2}){0,99}$') { throw 'Invalid exit countries.' }
                    if ($field -eq 'countries') { $common.ExitCountries=$codes } else { $common.ExcludeCountries=$codes }
                }
            }
            if ($request.bothHops) {
                if ($request.bothHops -notin 'Abroad','Exclude') { throw 'Invalid two-hop selection.' }
                $common.BothHops = [string]$request.bothHops
            }
            foreach ($key in 'relayCountries','excludeRelays','avoidCountries') {
                $codes = [string]$request.$key
                if ($codes -and $codes -notmatch '^[A-Za-z]{2}(,[A-Za-z]{2}){0,99}$') { throw 'Invalid entry server countries.' }
                if ($codes) { $common[$key] = $codes }
            }
            $entry = [string]$request.entryServer
            if ($entry) {
                if ($entry -notmatch '\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z') { throw 'Invalid entry server.' }
                $common.EntryServer = $entry
            }
            $companies = [string]$request.excludeHosts
            if ($companies) {
                if ($companies -notmatch '\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}(,[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}){0,29}\z') { throw 'Invalid hosting companies.' }
                $common.ExcludeProvider = $companies
            }
            foreach ($flag in 'SeparateCountries','StrictCountries','OwnedOnly','RamOnly') {
                if ($request.$flag -is [bool] -and $request.$flag) { $common[$flag]=$true }
            }
            if ($request.privacyMode -is [bool] -and $request.privacyMode) { $common.PrivacyMode = $true }
            if ($request.clearRelayFilter -is [bool] -and $request.clearRelayFilter) { $common.ClearRelayFilter = $true }
        }
    }
    if ($action -eq 'connect' -and $request.newExit -is [bool] -and $request.newExit) { $common.NewExit=$true }
    if ($action -eq 'connect' -and $request.sameCity -is [bool] -and $request.sameCity) { $common.SameCity=$true }
    elseif ($action -eq 'connect' -and $request.method -eq 'compare') { $common.CompareRoutes=$true; if ($request.speed -is [bool] -and $request.speed) { $common.CompareSpeed=$true } }
    switch ($action) {
        'firewall' {
            $mode = [string]$request.mode
            if ($mode -notin 'inspect','refresh','reset') { throw 'Unknown firewall action.' }
            & $tool -FirewallAction $mode @common
        }
        'dns' {
            # Hopscura.cmd checks the provider and ids. Custom servers cannot be sent here: they need an administrator prompt.
            $mode = [string]$request.mode
            if ($mode -notin 'set','pause','resume','blocking','speed') { throw 'Unknown DNS action.' }
            $spec = [ordered]@{}
            foreach ($field in 'provider','id','device','minutes') {
                $value = [string]$request.$field
                if ($value.Length -gt 64) { throw "Invalid DNS $field." }
                if ($value) { $spec[$field] = $value }
            }
            $list = [string]$request.providers
            if ($list) {
                if ($list -notmatch '\A[a-z0-9-]{1,32}(,[a-z0-9-]{1,32}){1,7}\z') { throw 'Invalid DNS providers.' }
                $spec.providers = $list
            }
            foreach ($field in 'ad','tracker','malware','adult','gambling','socialMedia') { if ($request.$field -is [bool]) { $spec[$field] = $request.$field } }
            & $tool -DnsAction $mode -DnsSpec (ConvertTo-Json $spec -Compress) @common
        }
        'killswitch' {
            $mode = [string]$request.mode
            if ($mode -notin 'on','off') { throw 'Unknown kill switch action.' }
            $switches = @{KillSwitch=$mode; StatusFile=$status; LogFile=$logFile}
            if ($request.lan -is [bool] -and !$request.lan) { $switches.BlockLan = $true }
            & $tool @switches
        }
        'obscura' {
            $name = [string]$request.name
            if ($name -notin 'padding','smallMtu','tcp','quantum','autoConnect','rotateKey','reconnect','lan') { throw 'Unknown Obscura setting.' }
            & $tool -ObscuraSetting $name -TurnOn:($request.on -is [bool] -and $request.on) @common
        }
        'privacy' { $env:HOPSCURA_DECK_CHECK='1'; & $tool -LeakCheck @common *> $null }
        'speed' { & $tool -SpeedTest @common }
        'disconnect' { & $tool -Disconnect @common }
        'entry' { & $tool -NewEntry @common }
        'connectExit' {
            $id = [string]$request.exit
            if ($id -notmatch '^[a-z0-9][a-z0-9-]{2,63}$') { throw "Not an exit id: '$id'." }
            & $tool -ExitId $id @common
        }
        'connect' {
            $where = if ([string]$request.where -eq 'Local') { 'Local' } else { 'International' }
            $samples = 5
            if ([string]$request.samples -match '^[0-9]{1,2}$' -and [int]$request.samples -ge 3 -and [int]$request.samples -le 15) { $samples = [int]$request.samples }
            $codes = '^\s*([A-Za-z]{2}([,; ]+[A-Za-z]{2})*)?\s*$'
            $only = [string]$request.countries
            $not = [string]$request.exclude
            if ($only -notmatch $codes) { throw "Countries must be two-letter codes, e.g. DE,NL: '$only'." }
            if ($not -notmatch $codes) { throw "Excluded countries must be two-letter codes, e.g. US: '$not'." }
            $pick = if ([string]$request.method -eq 'test') { 'T' } else { '1' }
            & $tool -Learned -Where $where -Action $pick -Samples $samples -ExitCountries $only -ExcludeCountries $not @common
        }
        default { throw "Unknown request '$action'." }
    }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    Set-Status 'error' $_.Exception.Message
    exit 1
} finally {
    # If the tool stopped without saying how it ended, say so.
    try {
        $last = Get-Content -LiteralPath $status -Raw -ErrorAction Stop | ConvertFrom-Json
        if ($last.stage -notin 'connected','disconnected','cancelled','error','leak','firewall','dns','killswitch','speed','obscura') { Set-Status 'error' 'The tool stopped before finishing. Try again.' }
    } catch { Set-Status 'error' 'The tool stopped before finishing. Try again.' }
    # What went wrong on the way, the oldest first. Something that was looked for and not there is not a problem.
    try {
        $last = Get-Content -LiteralPath $status -Raw | ConvertFrom-Json
        if ($last.stage -eq 'error' -or $last.killError -or $last.dnsError) {
            $places = @($Error | Where-Object { $_ -is [Management.Automation.ErrorRecord] -and $_.CategoryInfo.Category -ne 'ObjectNotFound' } | Select-Object -First 6 | ForEach-Object { Get-ErrorPlace $_ } | Select-Object -Unique)
            [array]::Reverse($places)
            [IO.File]::AppendAllText($logFile,(@($places | ForEach-Object { "error $_`r`n" }) -join ''))
        }
    } catch {}
    # The timeline: what this run did, and what asked for it. Checks and speed tests change nothing, so they are left out.
    try {
        $last = Get-Content -LiteralPath $status -Raw | ConvertFrom-Json
        $keep = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Hopscura' -Name Timeline -ErrorAction SilentlyContinue).Timeline -ne '0'
        if ($keep -and $request -and $last.stage -in 'connected','disconnected','cancelled','error','dns','killswitch','obscura' -and $last.mode -ne 'speed') {
            $why = [string]$request.why
            if ($why -notmatch '^[a-z]{1,12}$') { $why = switch ([string]$request.origin) { 'desktop' { 'app' } 'network' { 'auto' } default { 'deck' } } }
            $event = [ordered]@{k=[string]$last.stage; t=[DateTimeOffset]::Now.ToUnixTimeMilliseconds(); why=$why}
            # Nothing personal: a time or a number of hours, and of an error only a text that is in Hopscura itself, word for word.
            # Any other error has something filled in, such as a profile, a country or an address.
            $about = [string]$request.about; if ($about -notmatch '\A([0-9]{1,2}|[0-9]{2}:[0-9]{2})\z') { $about = '' }
            $text = [string]$last.text
            if ($last.stage -eq 'error' -and !$tool.Ast.Find({ param($n) $n -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.Value -ceq $text },$true)) { $text = '' }
            $note = @(if ($last.killError) { 'The kill switch did not start.' }; if ($last.dnsError) { 'Its DNS was not applied.' }) -join ' '
            $fields = @{about=$about; server=$last.server; city=$last.city; text=$text; note=$note}
            if ($last.stage -eq 'cancelled') { $event.kept = $last.connected -eq $true }
            # The exit stayed. What changed is the entry server.
            if ($last.entry -eq $true -and $last.stage -eq 'connected') { $event.k='entry'; $fields.server=$last.relay; $fields.city=$last.relayCity }
            foreach ($name in $fields.Keys) { $value = [string]$fields[$name]; if ($value) { $event[$name] = $value.Substring(0,[math]::Min(200,$value.Length)) } }
            [IO.File]::AppendAllText((Join-Path $data 'events.ndjson'),(ConvertTo-Json $event -Compress)+"`n")
        }
    } catch {}
    Remove-Item -LiteralPath $cancelFile -Force -ErrorAction SilentlyContinue
    # Say this run has ended: Windows can give its process id to another program.
    $runInfo.done = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    try { Write-WholeFile $runFile (ConvertTo-Json $runInfo -Compress) } catch {}
}
