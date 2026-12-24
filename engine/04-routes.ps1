function Get-RouteVerdict($State,$Policy,[string]$Expected) {
    $violation = Get-CountryViolation $State $Policy
    if ($violation) { return $violation }
    if (!$State.Relay.id -or !$State.Exit.id -or !$State.Relay.country_code -or !$State.Exit.country_code -or !$State.Transport) { return 'Incomplete' }
    if ($Expected -and $State.Exit.id -ne $Expected) { return 'Exit mismatch' }
    if (!$Expected) { return 'No target' }
    return 'Match'
}

function Get-LiveRoute($State) {
    $policy = Read-RoutePolicy
    $expected = (Get-ItemProperty -LiteralPath $StateKey -Name ExpectedExit -ErrorAction SilentlyContinue).ExpectedExit
    Get-RouteVerdict $State $policy $expected
}

function Initialize-RelayFilter {
    if ($script:RelayReady) { return }
    if ($Policy.only -or $Policy.exclude -or $Policy.relay -or $ClearRelayFilter -or $script:DropSkip) { Set-RelayPolicy $Policy }
    $script:DropSkip = $false
    $script:RelayReady = $true
}

# The app's "Maximum privacy", with the same lists (gui/Private.cs, which says why these). Neither server is ever in the home country.
function New-PrivateProfile([string]$HomeCode) {
    $abroad = { param($Codes) @($Codes | Where-Object { $_ -ne $HomeCode }) -join ',' }
    return @{where='Countries'; countries=(& $abroad ('CH','EE','FI','PL')); exclude=''; relay=@{only=(& $abroad ('CH','CZ','PL')); exclude=''}
        privacy=$true; test=$false; strict=$true; separate=$true; hosts='DataPacket'; owned=$true; dns=@{provider='obscura'}}
}

function Save-RouteProfile {
    $name = Read-Choice 'Profile name (letters, digits, underscore or dash)'
    if ($name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid name.' }
    if (((Get-ItemProperty -LiteralPath $ProfileKey -Name $name -ErrorAction SilentlyContinue).$name) -and
        (Read-Choice 'Overwrite this profile? [Y/N]') -ne 'Y') { return }
    $mode = Read-Choice 'Exit selection: Local, International, Countries, Abroad (both hops) or Exclude (both hops). Private fills in everything for maximum privacy'
    if ($mode -eq 'Private') {
        $profile = New-PrivateProfile $OriginCode
        if (!(Test-Path $ProfileKey)) { $null = New-Item -Path $ProfileKey -Force }
        Set-ItemProperty -LiteralPath $ProfileKey -Name $name -Value (ConvertTo-Json $profile -Compress)
        Write-Host "Saved $name. Exits in $($profile.countries), entry servers in $($profile.relay.only). Applying it replaces the entry server rules."
        Write-Host 'Strict mode is not a kill switch. Keep that on too, so traffic cannot leave outside the VPN.'
        return
    }
    if ($mode -notin 'Local','International','Countries','Abroad','Exclude') { throw 'Unknown exit selection.' }
    $only = if ($mode -eq 'Countries') { Read-Choice 'Exit countries (DE,NL)' }
    if ($mode -eq 'Countries' -and !(ConvertTo-CountrySet $only 'Exits').Count) { throw 'Enter exit countries.' }
    if ($mode -in 'Abroad','Exclude') {
        $exclude = Read-Choice 'Exclude from both hops (Abroad also excludes your home country)'
        $relay = New-RelayPolicy '' $exclude
        if ($mode -eq 'Exclude' -and !$relay.exclude) { throw 'Enter countries to exclude.' }
    } else {
        $exclude = Read-Choice 'Exclude exits (optional)'
        $null = ConvertTo-CountrySet $exclude 'Excluded exits'
        $relay = New-RelayPolicy (Read-Choice 'Allow only entry servers in these countries (blank for any)') (Read-Choice 'Never enter through these countries (optional)')
    }
    $entry = Read-Choice 'Entry server, e.g. BRU-001 (blank lets Obscura pick the fastest)'
    if ($entry) { $relay.id = [string](New-RelayPolicy '' '' $entry).relay }
    $hostList = ConvertTo-HostSet (Read-Choice 'Never exit at these hosting companies, e.g. DataPacket (optional)')
    $avoidHosts = @($hostList) -join ','
    $ownedOnly = (Read-Choice 'Exit only at servers Mullvad owns, not rented ones? [Y/N]') -eq 'Y'
    $privateRank = (Read-Choice 'Privacy Mode: choose an exit without pinging servers directly? [Y/N]') -eq 'Y'
    $test = (Read-Choice 'Test shortlisted exits through the tunnel before choosing? [Y/N]') -eq 'Y'
    $split = (Read-Choice 'Require different countries on each hop? [Y/N]') -eq 'Y'
    $strict = (Read-Choice 'Strict mode: disconnect if a hop ends up in the wrong country? [Y/N]') -eq 'Y'
    $profile = @{separate=$split;strict=$strict;where=$mode; countries=$only; exclude=$exclude; relay=$relay; privacy=$privateRank; test=$test}
    if ($avoidHosts) { $profile.hosts = $avoidHosts }
    if ($ownedOnly) { $profile.owned = $true }
    if ((Read-Choice "Use the DNS now in use ($((Get-DnsInfo).name)) with this profile? [Y/N, N keeps whatever is set]") -eq 'Y') {
        $dnsNow = Get-DnsInfo
        if ($dnsNow.provider -eq 'network') { throw 'A profile cannot use DNS outside the VPN.' }
        $profile.dns = @{provider=$dnsNow.provider; id=$dnsNow.id; device=($dnsNow.device -replace '--',' ')}
    }
    if (!(Test-Path $ProfileKey)) { $null = New-Item -Path $ProfileKey -Force }
    Set-ItemProperty -LiteralPath $ProfileKey -Name $name -Value (ConvertTo-Json $profile -Compress)
    Write-Host "Saved $name. Applying a profile replaces the entry server rules."
}

function Select-RouteProfile([string]$Name) {
    if ($Name -notmatch '^[a-z0-9_-]{1,32}$') { throw 'Invalid profile name.' }
    $Name = Resolve-ProfileName $Name
    $raw = (Get-ItemProperty -LiteralPath $ProfileKey -Name $Name -ErrorAction SilentlyContinue).$Name
    if (!$raw) { throw "Unknown profile: $Name" }
    $p = $raw | ConvertFrom-Json
    $ProfileDns = $null
    if ($p.dns) {
        if ($p.dns.provider -eq 'network') { throw 'A profile cannot use DNS outside the VPN.' }
        $null = Resolve-DnsChoice $p.dns
        $ProfileDns = $p.dns
    }
    if ($p.where -notin 'Local','International','Countries','Abroad','Exclude' -or $p.privacy -isnot [bool] -or $p.test -isnot [bool] -or
        $null -eq $p.relay.only -or $null -eq $p.relay.exclude) { throw 'Invalid profile data.' }
    $allow = ConvertTo-CountrySet $p.countries 'Exits'
    $deny = ConvertTo-CountrySet $p.exclude 'Excluded exits'
    if ($p.where -eq 'Countries' -and !$allow.Count) { throw 'Profile needs exit countries.' }
    $BothHops = if ($p.where -in 'Abroad','Exclude') { $p.where } else { '' }
    $AvoidCountries = $p.exclude
    $EntryServer = [string]$p.relay.id
    $Policy = New-RelayPolicy $p.relay.only $p.relay.exclude $EntryServer
    $ClearRelayFilter = !$Policy.only -and !$Policy.exclude -and !$EntryServer
    $script:RelayReady = $false
    $IncludeSet = $allow
    $ExcludeSet = $deny
    $HostSet = ConvertTo-HostSet $p.hosts
    # In a copy, so it ends with the profile.
    if ($p.owned -eq $true) { $Filter = $Filter.Clone(); $Filter.Owned = $true }
    $SeparateCountries = $p.separate -eq $true
    $StrictCountries = $p.strict -eq $true
    $PrivacyMode = $p.privacy
    $Where = if ($p.where -eq 'Local') { 'Local' } else { 'International' }
    $Action = if ($p.test) { 'T' } else { '1' }
    $ProfileName = $Name
}

