# Runs Hopscura's DNS relay (dns-relay.cs, made from the Windows one). Started by hopscura-dns-relay.service, not by hand.
# It answers on 127.0.0.55 only, reaches providers from the VPN's address only, checks their certificates,
# and never sends an unencrypted lookup.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$out = ([string]$env:RUNTIME_DIRECTORY).Split(':')[0]
$c = @{up=@(); via=@()}
foreach ($line in [IO.File]::ReadAllLines((Join-Path $env:CREDENTIALS_DIRECTORY 'choice'))) {
    $name,$value = $line.Split('=',2)
    if ($name -in 'up','via') { $c[$name] += $value } else { $c[$name] = $value }
}
Add-Type -Path (Join-Path $PSScriptRoot 'dns-relay.cs')
$up = @(foreach ($row in $c.up) {
    $p = $row.Split('|')
    $u = [Hopscura.DnsUpstream]::new(); $u.Key = $p[0]; $u.Addresses = $p[1].Split(','); $u.Tls = $p[2]; $u.Target = $p[3]
    $u
})
if (!$up.Count) { throw 'There is no provider to ask.' }
$key = if ($c.key) { [Convert]::FromBase64String($c.key) } else { [byte[]]::new(0) }
[Hopscura.DnsRelay]::Start('127.0.0.55',53,$up,[string[]]$c.via,($c.mode -eq 'spread'),$key)
[IO.File]::WriteAllText("$out/ready",'')

# NextDNS's usual addresses can lead far away. So after connecting this does what ping.nextdns.io does: it gets the servers
# near the exit, times a connection to each and uses the two fastest, from two hosting companies if possible.
function Measure-Edge([string]$Address) {
    $times = @(foreach ($i in 1..3) {
        $o = & curl -q -s -o /dev/null -m 4 -w '%{time_connect}' --resolve "dns.nextdns.io:443:$Address" 'https://dns.nextdns.io/' 2>$null
        if ($LASTEXITCODE -eq 0 -and $o) { [double]::Parse($o,[cultureinfo]::InvariantCulture)*1000 }
    })
    if ($times.Count -ge 2) { ($times | Sort-Object)[1] }
}
function Select-Edges {
    $list = (& curl -q -s -m 8 'https://dns.nextdns.io/servers') -join '' | ConvertFrom-Json
    $found = @(foreach ($s in ($list | Select-Object -First 10)) {
        $address = @($s.ips | Where-Object { $_ -match '\A\d{1,3}(\.\d{1,3}){3}\z' })[0]
        $ms = if ($address) { Measure-Edge $address }
        if ($null -ne $ms) { $n = ([string]$s.hostname) -replace '-\d+\.edge\.nextdns\.io$',''; [pscustomobject]@{IP=$address; Ms=[math]::Round($ms); Name=$n; Company=$n.Split('-')[0]} }
    }) | Sort-Object Ms
    $found = @($found)
    if (!$found.Count) { return }
    $other = $found | Where-Object { $_.Company -ne $found[0].Company } | Select-Object -First 1
    @($found[0],$(if ($other) { $other } else { $found[1] })) | Where-Object { $_ }
}
$usual = $up[0].Addresses
$last = ''
while ($true) {
    Start-Sleep -Seconds 2
    if (!$c.nextdns) { continue }
    $connected = try { [IO.File]::ReadAllText('/run/hopscura/dns.connected') } catch { '' }
    if ($connected -eq $last) { continue }
    $last = $connected
    $edges = @(try { Select-Edges } catch {})
    # The usual ones stay behind them, for when the nearest stop answering.
    $up[0].Addresses = [string[]](@($edges.IP) + $usual | Where-Object { $_ })
    [IO.File]::WriteAllText("$out/note",$(if ($edges.Count) { ($edges | ForEach-Object { "$($_.Name) $($_.Ms) ms" }) -join ', ' } else { 'usual addresses' }))
}
