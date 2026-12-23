# DNS tests. Windows' DNS settings, registry writes and tasks are replaced with in-memory copies, so nothing on this PC changes.
# -Live also asks every built-in provider for example.com.
param([switch]$Live)
$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'
$body=[scriptblock]::Create([IO.File]::ReadAllText($file))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
function Assert-Rejected([scriptblock]$operation,$why) { try { $null=& $operation } catch { return }; throw "Accepted: $why" }

# Removal, on a real key of its own: deleted when Windows allows it, otherwise emptied.
$StateKey='HKCU:\Software\HopscuraTest'
foreach ($refuse in $false,$true) {
    $null=New-Item -Path $StateKey -Force; Set-ItemProperty -LiteralPath $StateKey -Name KillSwitch -Value 'x'; Set-ItemProperty -LiteralPath $StateKey -Name DnsServers -Value 'y'
    if ($refuse) { function Remove-Item { throw 'Requested registry access is not allowed.' } }
    Remove-MachineState
    if ($refuse) { Assert-True (!(Get-Item -LiteralPath $StateKey).ValueCount) 'Settings left behind'; Microsoft.PowerShell.Management\Remove-Item Function:\Remove-Item }
    Assert-True ($refuse -eq (Test-Path -LiteralPath $StateKey)) 'Key not removed'
}
Remove-Item -LiteralPath $StateKey -Recurse -Force

$TunnelDns='10.64.0.1'; $NrptKey='nrpt'; $StateKey='state'; $SettingsKey='user'; $DnsTaskName='Obscura Custom DNS'
$reg=@{nrpt=@{GenericDNSServers='100.64.0.1'}; state=@{}; user=@{}}
$doh=@{'9.9.9.9'=@{ServerAddress='9.9.9.9';DohTemplate='https://dns.quad9.net/dns-query';AutoUpgrade=$false;AllowFallbackToUdp=$false}}
$task=$null
function Test-Path { param($Path,$LiteralPath) return $reg.ContainsKey("$Path$LiteralPath") }
function New-Item { param($Path,[switch]$Force) $reg[$Path]=@{} }
function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction)
    if (!$reg.ContainsKey($LiteralPath)) { if ($ErrorAction -eq 'Stop') { throw 'missing' }; return }
    [pscustomobject]$reg[$LiteralPath] }
function Set-ItemProperty { param($LiteralPath,$Name,$Value,$Path) $reg["$Path$LiteralPath"][$Name]=$Value }
function Remove-ItemProperty { param($LiteralPath,$Name,$ErrorAction) foreach($n in $Name){$reg[$LiteralPath].Remove($n)} }
function Get-DnsClientDohServerAddress { param($ServerAddress,$ErrorAction) if($ServerAddress){if($script:doh[$ServerAddress]){[pscustomobject]$script:doh[$ServerAddress]}}else{$script:doh.Values|ForEach-Object{[pscustomobject]$_}} }
function Add-DnsClientDohServerAddress { param($ServerAddress,$DohTemplate,$AllowFallbackToUdp,$AutoUpgrade) if($script:failAdd){throw 'no'}; $script:doh[$ServerAddress]=@{ServerAddress=$ServerAddress;DohTemplate=$DohTemplate;AutoUpgrade=$AutoUpgrade;AllowFallbackToUdp=$AllowFallbackToUdp} }
function Set-DnsClientDohServerAddress { param($ServerAddress,$DohTemplate,$AllowFallbackToUdp,$AutoUpgrade,$ErrorAction) $script:doh[$ServerAddress]=@{ServerAddress=$ServerAddress;DohTemplate=$DohTemplate;AutoUpgrade=$AutoUpgrade;AllowFallbackToUdp=$AllowFallbackToUdp} }
function Remove-DnsClientDohServerAddress { param([Parameter(ValueFromPipeline)]$ServerAddress) $script:doh.Remove($ServerAddress) }
function Clear-DnsClientCache {}
function Get-ScheduledTask { param($TaskName,$TaskPath,$ErrorAction) if($script:task){$script:task} }
function Stop-ScheduledTask { param($TaskName,$ErrorAction) }
function Unregister-ScheduledTask { param($TaskName,$Confirm) $script:task=$null }
function Register-DnsKeeper($Script,$Description) { $script:keeper=$Script; $script:task=[pscustomobject]@{State='Running';Description=(ConvertTo-Json $Description -Compress -Depth 5)} }
function Get-NetAdapter { param($ErrorAction) [pscustomobject]@{Name='Obscura';InterfaceDescription='Obscura';ifIndex=9;Status='Up'} }
function Get-DnsClientServerAddress { param($InterfaceIndex,$AddressFamily,$ErrorAction) [pscustomobject]@{ServerAddresses=@('100.64.0.1')} }
function Write-Host {}
$StatusFile=''; $CancelFile=''

# Every preset is well formed, and the app and the settings page offer exactly the same ones.
$catalog=Get-DnsCatalog; $listed=Get-ListedDns
$DnsRelayAddress='127.0.0.54'; $DnsRelayFile='relayfile'
foreach ($k in $catalog.Keys) {
    $c=Resolve-DnsChoice @{provider=$k}; $raw=$catalog[$k]
    Assert-True ($raw.servers.Count -eq 2 -and $raw.tls -match '\A[a-z0-9.-]+\.[a-z0-9]+\z' -and $c.template -like 'https://*/*' -and !$c.relay -and $c.servers[0] -eq $raw.servers[0]) "Bad preset $k"
    $null=Test-CustomDns $raw.servers $raw.template
}
$root=Split-Path $PSScriptRoot
$code=[IO.File]::ReadAllText("$root\gui\Dns.cs")
$app,$retired=@(foreach ($part in 'Presets','Retired') { ,@([regex]::Matches([regex]::Match($code,"(?s)Preset\[\] $part=\{.*?\r?\n \};").Value,'new Preset\("([a-z0-9-]+)"') | ForEach-Object { $_.Groups[1].Value }) })
$page=[regex]::Matches([IO.File]::ReadAllText("$root\com.nimloft.obscura.sdPlugin\ui\utility.html"),'<option value="([a-z0-9-]+)" data-dns') | ForEach-Object { $_.Groups[1].Value }
Assert-True ($listed.Count -eq 13 -and ($app -join ' ') -ceq ($listed -join ' ')) 'The app lists other DNS providers than the engine'
Assert-True (((@($app)+@($retired)) -join ' ') -ceq (@($catalog.Keys) -join ' ')) 'The app and the engine keep different providers from 1.1.0'
Assert-True (($page -join ' ') -ceq ($listed -join ' ')) 'The key settings list other DNS providers than the engine'

# Requests come from an unelevated program.
foreach ($bad in @{provider='nope'},@{provider=''},@{provider='nextdns';id='12345'},@{provider='nextdns';id="abcdef`n"+'x'},@{provider='controld';id="ab/../c"},@{provider='controld';id="abc';x"},@{provider='custom'},@{provider='nextdns'},@{provider='spread';providers='dnssb'},@{provider='spread';providers='dnssb,nope'},@{provider='spread';providers='dnssb,'},@{provider='spread';providers='dnssb,dnssb'},@{provider='spread';providers='dnssb,ffmuc,ledns,fdn,cznic,restena,quad9,adguard,dnsforge'}) {
    Assert-Rejected { Resolve-DnsChoice $bad } ($bad | ConvertTo-Json -Compress)
}
foreach ($bad in @(@('1.2.3'),''),@(@('9.9.9.9;8.8.8.8'),''),@(@(),''),@(@('9.9.9.9'),'http://x/dns'),@(@('9.9.9.9'),"https://x/d'; calc"),@(@('9.9.9.9'),"https://x/d`n"),@(@('fe80::1%4'),'')) {
    Assert-Rejected { Test-CustomDns $bad[0] $bad[1] } ($bad | ConvertTo-Json -Compress)
}
Assert-True ((Resolve-DnsChoice @{provider='nextdns';id='ABCDEF';device='My PC!'}).template -ceq 'https://dns.nextdns.io/abcdef/My--PC') 'NextDNS address'
Assert-True ((Resolve-DnsChoice @{provider='controld';id='abcd1234';device='My PC'}).template -ceq 'https://dns.controld.com/abcd1234/My-PC') 'Control D address'
# A request can name custom servers but not supply them.
Set-DnsState DnsCustom '{"servers":["10.0.0.53"],"template":""}'
Assert-True ((Resolve-DnsChoice ('{"provider":"custom","servers":["6.6.6.6"]}'|ConvertFrom-Json)).servers[0] -eq '10.0.0.53') 'Unapproved custom servers used'

# Set, inspect, switch and remove. An address Windows already knew keeps its old settings afterwards.
Set-Dns (Resolve-DnsChoice @{provider='quad9'})
Assert-True ($reg.nrpt.GenericDNSServers -eq '9.9.9.9;149.112.112.112' -and $doh['9.9.9.9'].AutoUpgrade -and $doh['149.112.112.112']) 'Quad9 not applied'
$i=Get-DnsInfo
Assert-True ($i.provider -eq 'quad9' -and $i.encrypted -and $i.health -eq 'checking') 'State after setting'
$doh['9.9.9.9'].AllowFallbackToUdp=$true
Assert-True (!(Get-DnsInfo).encrypted) 'Called encrypted with plain fallback allowed'
$doh['9.9.9.9'].AllowFallbackToUdp=$false
Assert-True ((Test-SameDns (Resolve-DnsChoice @{provider='quad9'})) -and !(Test-SameDns (Resolve-DnsChoice @{provider='adguard'}))) 'Same DNS check'
# On the way to another provider, the old one must not be asked in plain text.
$plainRemove=${function:Remove-DnsClientDohServerAddress}; $script:exposed=$false
function Remove-DnsClientDohServerAddress { param([Parameter(ValueFromPipeline)]$ServerAddress) if ($reg.nrpt.GenericDNSServers -match [regex]::Escape($ServerAddress)) { $script:exposed=$true }; $script:doh.Remove($ServerAddress) }
Set-Dns (Resolve-DnsChoice @{provider='controld-p2'})
Assert-True (!$exposed) 'Encryption was removed from a server still in use'
Assert-True (!$doh['9.9.9.9'].AutoUpgrade -and !$doh['149.112.112.112'] -and $doh['76.76.2.11']) 'Old provider left behind'
Set-DnsState DnsHealth failing; Set-DnsState DnsCheckedAt ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
Assert-True ((Get-DnsInfo).health -eq 'failing') 'Failure not reported'
$reg.nrpt.GenericDNSServers='100.64.0.1'
Assert-True ((Get-DnsInfo).health -eq 'applying' -and !(Get-DnsInfo).encrypted) 'Obscura rewrote the rule'

# The kill switch blocks the local network, so DNS there would leave the PC without lookups.
$reg.state.KillSwitch='{"on":true,"lan":true}'; $had=$reg.nrpt.GenericDNSServers; $approved=$reg.state.DnsCustom
foreach ($ip in '192.168.1.1','10.0.0.53','172.20.0.1','fd00::1') {
    Assert-Rejected { Invoke-DnsAction 'custom' (ConvertTo-Json @{servers=@('9.9.9.9',$ip);template=''} -Compress) } "$ip with the kill switch on"
    Assert-Rejected { Set-Dns @{provider='custom';servers=@($ip);template=''} } "$ip from a profile with the kill switch on"
}
Assert-True ($reg.nrpt.GenericDNSServers -eq $had -and $reg.state.DnsCustom -eq $approved) 'A refused DNS server changed something'
Assert-DnsAllowed 'custom' @('9.9.9.9','10.64.0.1','2620:fe::fe')
$reg.state.KillSwitch='{"on":false,"lan":true}'; Assert-DnsAllowed 'custom' @('192.168.1.1')

# Profiles: apply once, and report a failure without throwing after the VPN has connected.
$ProfileDns=@{provider='adguard'}
Assert-True ((Use-ProfileDns) -eq '' -and $reg.nrpt.GenericDNSServers -like '94.140.*') 'Profile DNS not applied'
$ProfileDns=@{provider='nextdns'}
Assert-True ((Use-ProfileDns 3>$null) -match 'NextDNS profile') 'Profile DNS error lost'
$script:failAdd=$true
Assert-Rejected { Set-Dns (Resolve-DnsChoice @{provider='dnssb'}) } 'a failed DNS change'
Assert-True (!$exposed) 'A failed change exposed a server still in use'
Assert-True ($reg.nrpt.GenericDNSServers -eq '100.64.0.1' -and !$task) 'Failed change left DNS half applied'
$script:failAdd=$false

# Runs the SYSTEM task's own script against the same in-memory settings, one pass per Sleep.
function Invoke-Keeper([int]$Passes,[scriptblock]$Each={}) {
    $script:pass=0; $script:clock=[datetime]'2026-01-01'
    function Get-Date { $script:clock }
    function Start-Sleep { param($Seconds,$Milliseconds) $script:clock=$script:clock.AddSeconds(20); $script:pass++; & $Each $script:pass; if($script:pass -ge $Passes){throw 'end keeper'} }
    try { & ([scriptblock]::Create($script:keeper)) } catch { if($_.Exception.Message -ne 'end keeper'){throw} }
}
$script:answers=$true
function Resolve-DnsName { param($Name,$Type,[switch]$DnsOnly,[switch]$QuickTimeout,$ErrorAction) if(!$script:answers){throw 'timeout'} }
Set-Dns (Resolve-DnsChoice @{provider='quad9'})
$reg.nrpt.GenericDNSServers='100.64.0.1'
Invoke-Keeper 6
Assert-True ($reg.nrpt.GenericDNSServers -eq '9.9.9.9;149.112.112.112' -and $reg.state.DnsHealth -eq 'ok') 'Task did not re-apply DNS after a reconnect'
$script:answers=$false
Invoke-Keeper 14
Assert-True ($reg.state.DnsHealth -eq 'failing' -and $reg.nrpt.GenericDNSServers -eq '9.9.9.9;149.112.112.112') 'A failing provider must be reported, not replaced'
$script:answers=$true
Suspend-DnsFilter 5
Assert-True ($reg.nrpt.GenericDNSServers -eq $TunnelDns -and (Get-DnsInfo).health -eq 'paused') 'Not paused'
Invoke-Keeper 2
Assert-True ($reg.nrpt.GenericDNSServers -eq $TunnelDns) 'Task ended the pause early'
Set-DnsState DnsPausedUntil 0
Invoke-Keeper 2
Assert-True ($reg.nrpt.GenericDNSServers -eq '9.9.9.9;149.112.112.112') 'Filter did not come back'
foreach ($m in 0,61) { Assert-Rejected { Suspend-DnsFilter $m } "pause of $m minutes" }
# Disconnected: the rule is gone and must not be created.
$reg.Remove('nrpt'); Invoke-Keeper 2
Assert-True (!$reg.ContainsKey('nrpt')) 'Task created a rule while disconnected'
Assert-Rejected { Suspend-DnsFilter 5 } 'pausing while disconnected'
$reg.nrpt=@{GenericDNSServers='100.64.0.1'}
Set-Dns @{provider='obscura'}
Assert-True (!$task -and $reg.nrpt.GenericDNSServers -eq '100.64.0.1' -and !$doh['149.112.112.112']) 'Obscura DNS not restored'
# Pausing Obscura's own filters uses a temporary task that removes itself.
Suspend-DnsFilter 5
Assert-True ($task -and (Get-DnsInfo).provider -eq 'obscura' -and (Get-DnsInfo).health -eq 'paused') 'Own filters not paused'
Set-DnsState DnsPausedUntil 0
Invoke-Keeper 3
Assert-True (!$task -and $reg.nrpt.GenericDNSServers -eq '100.64.0.1') 'Own filters not restored'
$reg.nrpt.GenericDNSServers=$TunnelDns
Assert-Rejected { Suspend-DnsFilter 5 } 'pausing without a filter'

# Hopscura's own DNS service. Needs the installed helper, and Mullvad's DNS answers until the task has started it.
$reg.nrpt.GenericDNSServers='100.64.0.1'
Assert-Rejected { Set-Dns (Resolve-DnsChoice @{provider='spread'}) } 'spreading without the helper'
Assert-True ($reg.nrpt.GenericDNSServers -eq '100.64.0.1') 'Refusal changed DNS'
$reg.relayfile=@{}
$plainKeeper=${function:Register-DnsKeeper}
function Register-DnsKeeper($Script,$Description) { $script:during=$reg.nrpt.GenericDNSServers; & $plainKeeper $Script $Description; $script:keeper=$Script; $script:task=[pscustomobject]@{State='Running';Description=(ConvertTo-Json $Description -Compress -Depth 5)}; if($script:broken){$reg.state.DnsError='port in use'}else{$reg.nrpt.GenericDNSServers=$DnsRelayAddress} }
$choice=Resolve-DnsChoice @{provider='spread';providers='dnssb,quad9,controld-p0'}
Set-Dns $choice; Save-DnsId $choice
Assert-True ($during -eq $TunnelDns -and $reg.user.DnsSpread -eq 'dnssb,quad9,controld-p0') 'Spread not applied'
$i=Get-DnsInfo
Assert-True ($i.relay -eq 'spread' -and $i.encrypted -and $i.over -eq 'DNS.SB, Quad9, Control D Free') "Spread shown as $($i | ConvertTo-Json -Compress)"
Assert-True ((Test-SameDns (Resolve-DnsChoice @{provider='spread'})) -and !(Test-SameDns (Resolve-DnsChoice @{provider='spread';providers='dnssb,cloudflare'}))) 'Same spread check'
$up=(New-DnsRelayConfig $choice).up; $key=$reg.state.DnsSpreadKey
Assert-True ($up[0].t -eq 'dot.sb' -and $up[1].t -eq 'dns.quad9.net' -and $up[2].t -eq 'p0.freedns.controld.com') 'Wrong way to reach a provider'
$null=New-DnsRelayConfig $choice; Assert-True ($key -and $key -eq $reg.state.DnsSpreadKey) 'Sites would move to other providers'
$eight=Resolve-DnsChoice @{provider='spread';providers=($listed[0..7] -join ',')}
Assert-True (([Text.Encoding]::Unicode.GetByteCount((New-DnsKeeperScript (New-DnsKeeperConfig $eight)))*4/3) -lt 31000) 'The task script is too long with eight providers'
# Providers that were removed: a saved list or a running task falls back to the ones that are left, or to the usual four.
$usual='dnssb,cloudflare,controld-p0,adguard-unfiltered'
foreach ($x in @('dnssb,ledns,ffmuc,aquilenet',$usual),@('dnssb,ledns,quad9','dnssb,quad9'),@('controld-hagezi-pro,dns4eu',$usual)) {
    $reg.user.DnsSpread=$x[0]; Assert-True (((Resolve-DnsChoice @{provider='spread'}).over -join ',') -eq $x[1]) "Saved list $($x[0])"
    $d=$script:task.Description | ConvertFrom-Json; $d.over=@($x[0].Split(',')); $script:task.Description=$d | ConvertTo-Json -Compress -Depth 5
    Restart-DnsRelay; Assert-True ((@((Get-DnsTaskConfig).over) -join ',') -eq $x[1]) "Running list $($x[0])"
}
foreach ($bad in 'dnssb,ledns','dnssb,dns4eu') { Assert-Rejected { Resolve-DnsChoice @{provider='spread';providers=$bad} } "spreading over $bad" }
Set-Dns (Resolve-DnsChoice @{provider='oblivious'})
Assert-True ((Get-DnsInfo).relay -eq 'oblivious' -and (New-DnsRelayConfig (Resolve-DnsChoice @{provider='oblivious'})).relays.Count -eq 2) 'Oblivious DNS not applied'
$script:broken=$true
Assert-Rejected { Set-Dns (Resolve-DnsChoice @{provider='oblivious'}) } 'a DNS service that did not start'
Assert-True ($reg.nrpt.GenericDNSServers -eq '100.64.0.1' -and !$task) 'DNS left pointing at a service that did not start'
Set-Item Function:\Register-DnsKeeper $plainKeeper; $reg.Remove('relayfile')

# The service itself, on a loopback port, with made-up providers that count what they are asked. Nothing leaves this PC.
$fake=@'

namespace Hopscura { public static class Fake {
    public static List<string> Asked = new List<string>(); public static int Code; public static string Down = "";
    public static void Use() { DnsRelay.TestAnswer = (u, q) => { lock (Asked) Asked.Add(u.Key); if (u.Key == Down) throw new IOException(); var r = (byte[])q.Clone(); r[2] |= 0x80; r[3] = (byte)(r[3] & 0xF0 | (Asked.Count == 1 || Code == 2 ? 2 : 0)); return r; }; }
} }
'@
Add-Type -TypeDefinition ([IO.File]::ReadAllText((Join-Path $root 'com.nimloft.obscura.sdPlugin\elevated\DnsRelay.cs'))+$fake) -ReferencedAssemblies System,System.Core
# The published example of the encryption behind Oblivious DNS (RFC 9180, A.1.1).
Assert-True ([Hopscura.DnsRelay]::SealWith('52c4a758a802cd8b936eceea314432798d5baf2d7e9235dc084ab1b9cfa2f736','37fda3567bdbd628e88668c3c8d7e97d1d1253b6d4ea6d44c150f741f1bf4431','3948cfe0ad1ddb695d780e59077195da6c56506b027329794ab02bca80815c4d','4f6465206f6e2061204772656369616e2055726e','436f756e742d30','4265617574792069732074727574682c20747275746820626561757479') -eq
    'f938558b5d72f1a23810b4be2ab4f84331acc02fc97babc53a52ae8218a355a96d8770ac83d07bea87e13c512a') 'Oblivious DNS encryption'
foreach ($x in @('www.example.com','example.com'),@('a.b.news.co.uk','news.co.uk'),@('Example.COM.','example.com'),@('localhost','localhost'),@('cdn.site.de','site.de')) { Assert-True ([Hopscura.DnsRelay]::SiteOf($x[0]) -ceq $x[1]) "Site of $($x[0])" }
$fakes=@(foreach ($n in 'a','b','c') { $u=New-Object Hopscura.DnsUpstream; $u.Key=$n; $u.Addresses=[string[]]@('127.0.0.1'); $u.Tls='provider.invalid'; $u })
$free=[Net.Sockets.UdpClient]::new(0); $testPort=$free.Client.LocalEndPoint.Port; $free.Close()
Assert-Rejected { [Hopscura.DnsRelay]::Start('0.0.0.0',$testPort,$fakes,@(),$true,[byte[]](1,2,3)) } 'listening for the whole network'
[Hopscura.DnsRelay]::TestSource='127.0.0.1'
[Hopscura.DnsRelay]::Start('127.0.0.1',$testPort,$fakes,@(),$true,[byte[]](1..32))
$firsts=@(1..300 | ForEach-Object { [Hopscura.DnsRelay]::FirstFor("site$_.com") })
Assert-True (@($firsts | Group-Object | Where-Object { $_.Count -gt 60 }).Count -eq 3 -and [Hopscura.DnsRelay]::FirstFor('site7.com') -eq $firsts[6]) 'Sites are not spread evenly, or not kept'
# No provider can be reached, so the answer is a failure (code 2) and never an unencrypted lookup.
$client=[Net.Sockets.UdpClient]::new(); $client.Client.ReceiveTimeout=12000; $client.Connect('127.0.0.1',$testPort)
$q=New-DnsQuery 'example.com'; $null=$client.Send($q,$q.Length); $from=[Net.IPEndPoint]::new([Net.IPAddress]::Any,0); $r=$client.Receive([ref]$from)
# A name that cannot be looked up is not told to every provider: one other is asked, and its answer counts.
[Hopscura.Fake]::Use()
foreach ($x in @(2,'',2,2),@(0,'',2,0),@(2,'second',2,2)) {
    [Hopscura.Fake]::Asked.Clear(); [Hopscura.Fake]::Code=$x[0]; $site="broken$($x[0])$($x[1]).com"
    [Hopscura.Fake]::Down=if ($x[1]) { @('a','b','c' | Where-Object { $_ -ne [Hopscura.DnsRelay]::FirstFor($site) })[0] } else { '' }
    $b=New-DnsQuery $site; $null=$client.Send($b,$b.Length); $s=$client.Receive([ref]$from)
    Assert-True ([Hopscura.Fake]::Asked.Count -eq $x[2] -and ($s[3] -band 15) -eq $x[3]) "$site asked $([Hopscura.Fake]::Asked -join ','), code $($s[3] -band 15)"
}
$client.Close()
Assert-True ($r[0] -eq $q[0] -and $r[1] -eq $q[1] -and ($r[3] -band 15) -eq 2 -and $r[7] -eq 0) 'Unreachable providers did not give a failure'

# A task from 1.0.0 is registered again with the same NextDNS profile and device.
$script:task=[pscustomobject]@{State='Running';Description='{"label":"NextDNS abcdef, encrypted","nextdns":true,"template":"https://dns.nextdns.io/abcdef/My--PC","servers":["45.90.28.0","45.90.30.0"]}'}
Assert-True ((Get-DnsInfo).provider -eq 'nextdns') 'Old task not recognised'
Update-DnsTask
$c=Get-DnsTaskConfig
Assert-True ($c.ver -eq 2 -and $c.id -eq 'abcdef' -and $c.device -eq 'My--PC' -and $c.template -eq 'https://dns.nextdns.io/abcdef/My--PC') 'Old NextDNS setup changed'
Assert-True (([Text.Encoding]::Unicode.GetByteCount($keeper)*4/3) -lt 24000) 'The task script is too long for a command line'
# Windows 10 has no DNS over HTTPS commands. Refuse before touching the working DNS.
function Get-Command {}
Assert-Rejected { Set-Dns (Resolve-DnsChoice @{provider='quad9'}) } 'encrypted DNS on Windows 10'
Assert-True ((Get-DnsTaskConfig).id -eq 'abcdef') 'Refusal changed DNS'
# Without a saved NextDNS ID, the terminal menu must still open there, so that option 4 can bring Obscura's own DNS back.
& {
    function Get-DnsClientDohServerAddress { throw [Management.Automation.CommandNotFoundException]::new('No such command') }
    function Get-PhysicalAdapter {}
    function Test-CurrentDns {}
    function Read-Choice { $script:picks[$script:pick++] }
    $reg.user=@{}; $script:picks='4',''; $script:pick=0
    $script:task=[pscustomobject]@{State='Running';Description='{"ver":2,"provider":"custom","name":"Custom DNS","servers":["10.0.0.53"],"template":""}'}
    try { Show-DnsMenu } catch { throw "The DNS menu stopped on Windows 10: $($_.Exception.Message)" }
    Assert-True ($pick -eq 2 -and !(Get-DnsTaskConfig)) 'Option 4 did not restore Obscura DNS on Windows 10'
}
# Resuming waits for the background task to put the filter back. If it does not, that is what is said.
& {
    function Get-DnsTaskConfig { @{provider='quad9'} }; function Start-Sleep { $script:slept++; if ($slept -ge $backAt) { $script:rule='9.9.9.9' } }; function Get-NrptServers { $rule }
    function New-TestClock { New-Object psobject | Add-Member -PassThru ScriptProperty Elapsed { [timespan]::FromSeconds($slept) } }
    . ([scriptblock]::Create(${function:Resume-DnsFilter}.ToString().Insert(0,'function Resume-DnsFilter {').Replace('[Diagnostics.Stopwatch]::StartNew()','(New-TestClock)')+'}'))
    $script:slept=0; $script:rule=$TunnelDns; $backAt=3; Resume-DnsFilter
    $script:slept=0; $script:rule=$TunnelDns; $backAt=1000; Assert-Rejected { Resume-DnsFilter } 'a filter that did not come back'
}
'DNS checks passed'

if ($Live) {
    Remove-Item Function:\Get-Command,Function:\Write-Host
    foreach ($k in $catalog.Keys) {
        $c=$catalog[$k]
        foreach ($ip in $c.servers) {
            $ms=@(Measure-TlsLookup $ip $c.tls @('example.com','example.com') '')
            "{0,-22} {1,-16} {2,6:N1} ms" -f $k,$ip,$ms[1]
        }
    }
    'Live providers answered'
}
