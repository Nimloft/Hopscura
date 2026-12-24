# ============================================================================================
# Leak check: where traffic and DNS lookups come out, using Mullvad's own check (am.i.mullvad.net)
# ============================================================================================
# none: nothing answers over IPv6. vpn: it leaves through Mullvad. leak: it leaves some other way.
function Get-Ipv6Path {
    if (!(Test-Ipv6Route)) { return 'none' }
    # IPv6 works, so the test site must answer before anything can be said. It sometimes does not at first.
    foreach ($try in 1..3) {
        if ($try -gt 1) { Write-Host 'The IPv6 test did not answer. Trying again...'; Start-Sleep -Seconds 2 }
        Test-Cancel
        $me = Read-Ipv6Address
        if ($me -and $me.ip) { return $(if ($me.mullvad_exit_ip) { 'vpn' } else { 'leak' }) }
    }
    return 'unknown'
}
function Read-Ipv6Address { try { ((& "$env:SystemRoot\System32\curl.exe" -q -6 --silent --fail --noproxy '*' --max-time 8 'https://ipv6.am.i.mullvad.net/json') -join '') | ConvertFrom-Json } catch {} }
function Test-Ipv6Route { $null = & "$env:SystemRoot\System32\curl.exe" -q -6 --silent --fail --noproxy '*' --max-time 5 'https://[2606:4700:4700::1111]/cdn-cgi/trace'; return $LASTEXITCODE -eq 0 }

# The DNS servers the test site saw. It has no page for a test it saw no lookup of, which is so for some exits every time.
function Read-DnsTest([string]$Token) {
    try { Read-Json "https://am.i.mullvad.net/dnsleak/$Token" | Where-Object { $_ } }
    catch { if ($_.Exception.Message -notmatch '\(404\)') { throw } }
}
function Invoke-LeakCheck {
    Write-Host 'Checking where your traffic and DNS lookups come out (am.i.mullvad.net)...'
    $me = Read-Json 'https://am.i.mullvad.net/json'
    $token = -join (1..24 | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    # The random hostname is unique. Leave the system DNS cache intact.
    for ($i = 1; $i -le 2; $i++) { try { $null = Resolve-DnsName "$token.dnsleak.am.i.mullvad.net" -Type A -QuickTimeout -ErrorAction Stop } catch {} }
    Start-Sleep -Milliseconds 1000
    $resolvers = @(Read-DnsTest $token)
    $state = if ($Admin -and $ObscuraInstalled) { try { Get-ObscuraState } catch { $null } }
    # DNS servers you chose: the ones in Windows' DNS policy (set by Obscura or by this tool's custom DNS), plus NextDNS
    # when its own test says you are using it.
    $chosen = @(Get-DnsClientNrptPolicy -ErrorAction SilentlyContinue | ForEach-Object { $_.NameServers } | Where-Object { $_ })
    $next = $null
    try { $next = ((& "$env:SystemRoot\System32\curl.exe" -q -s -L -m 10 https://test.nextdns.io) -join '') | ConvertFrom-Json } catch {}
    if ($next -and $next.status -eq 'ok') { $chosen += [string]$next.destIP }
    # Big providers answer from one address and look names up from others. Ask the chosen provider directly and compare.
    $provider = @(Get-DnsProviderServers)
    $providerNames = @($provider | ForEach-Object { [string]$_.organization } | Where-Object { $_ } | Select-Object -Unique)
    $chosen += @($provider | ForEach-Object { [string]$_.ip })
    $custom = Get-DnsTaskConfig
    if ($custom.proxy) { $chosen += @($custom.servers) }       # Windows' policy names dnsproxy on this PC instead

    $exitOk = [bool]$me.mullvad_exit_ip
    $via = if ($exitOk) { "Mullvad exit $($me.mullvad_exit_ip_hostname)" } else { 'not a Mullvad exit' }
    Write-Host "`nTraffic  $($me.ip)  $($me.city), $($me.country)  |  $via" -ForegroundColor $(if ($exitOk) { 'Green' } else { 'Yellow' })
    if (!$resolvers.Count) { Write-Warning 'DNS: no lookup reached the test server, so DNS could not be checked.' }
    $unknown = @()
    foreach ($r in $resolvers) {
        $mine = $r.mullvad_dns -or ([string]$r.ip -in $chosen) -or ([string]$r.organization -and [string]$r.organization -in $providerNames)
        if (!$mine) { $unknown += $r }
        $who = if ($r.mullvad_dns) { "Mullvad DNS $($r.mullvad_dns_hostname)" }
            elseif ($mine) { "your chosen DNS, $($r.organization)" } else { "not Mullvad DNS, $($r.organization)" }
        Write-Host "DNS      $($r.ip)  $($r.city), $($r.country)  |  $who" -ForegroundColor $(if ($mine) { 'Green' } else { 'Yellow' })
    }
    if ($next -and $next.status -eq 'ok') {
        $through = if ([string]$next.client -eq [string]$me.ip) { ', reached through the VPN' } else { '' }
        Write-Host "NextDNS  in use, $($next.protocol)$(if ($next.profile) { ', your profile is applied' })$through"
    }
    $dnsOk = $resolvers.Count -gt 0 -and !$unknown.Count
    $ipv6 = Get-Ipv6Path
    Write-Host "IPv6     $(@{none='no route, so nothing can leak'; vpn='through the VPN'; leak='NOT through the VPN'; unknown='could not be checked'}[$ipv6])" -ForegroundColor $(if ($ipv6 -in 'none','vpn') { 'Green' } else { 'Yellow' })
    if ($state -and $state.State -ne 'connected') { Write-Host 'Obscura is not connected, so traffic goes out directly. That is expected.' }
    elseif (!$exitOk) { Write-Host 'Traffic is NOT going through the VPN.' -ForegroundColor Red }
    elseif ($ipv6 -eq 'leak') { Write-Host 'IPv6 traffic leaves outside the VPN. Turn IPv6 off for your network adapter, or turn on the kill switch.' -ForegroundColor Red }
    elseif ($dnsOk -and $ipv6 -eq 'unknown') { Write-Host 'Traffic and DNS go through the VPN. IPv6 works here but could not be checked, so run the check again.' -ForegroundColor Yellow }
    elseif ($dnsOk) { Write-Host 'No leaks: traffic goes through the VPN, and DNS goes to Mullvad DNS or the DNS you chose.' -ForegroundColor Green }
    elseif ($resolvers.Count -and $custom.provider -eq 'network') { Write-Host 'Traffic goes through the VPN. DNS goes to your own network, outside the VPN, as you chose.' -ForegroundColor Yellow }
    elseif ($resolvers.Count -and $custom -and !$provider.Count) { Write-Host 'Traffic goes through the VPN. The DNS servers seen could not be matched to your custom DNS provider, so check them above.' -ForegroundColor Yellow }
    elseif ($resolvers.Count) { Write-Host "Traffic goes through the VPN, but DNS lookups also reach $(@($unknown | ForEach-Object { $_.ip }) -join ', '), which is neither Mullvad DNS nor DNS you chose. This may be a DNS leak." -ForegroundColor Red }
    if ($StatusFile -and $env:HOPSCURA_DECK_CHECK -eq '1') {
        Write-Status 'leak' @{mullvad=$exitOk; dnsOk=$dnsOk; ipv6=$ipv6; checked=$resolvers.Count; connected=($state.State -eq 'connected'); exit=$state.Exit.id}
        return
    }
    Write-Status 'leak' @{ip=[string]$me.ip; country=[string]$me.country; mullvad=$exitOk; exit=[string]$me.mullvad_exit_ip_hostname
        dns=@($resolvers | ForEach-Object { [string]$_.ip }); dnsOk=$dnsOk; ipv6=$ipv6}
}

