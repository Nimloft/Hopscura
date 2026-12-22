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
$catalog=Get-DnsCatalog
foreach ($k in $catalog.Keys) {
    $c=Resolve-DnsChoice @{provider=$k}
    Assert-True ($c.servers.Count -eq 2 -and $c.template -like 'https://*/*' -and $c.tls) "Bad preset $k"
    $null=Test-CustomDns $c.servers $c.template
}
$root=Split-Path $PSScriptRoot
$app=[regex]::Matches([IO.File]::ReadAllText("$root\gui\Dns.cs"),'new Preset\("([a-z0-9-]+)"') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -notin 'obscura','controld','nextdns','custom','network' }
$page=[regex]::Matches([IO.File]::ReadAllText("$root\com.nimloft.obscura.sdPlugin\ui\utility.html"),'<option value="([a-z0-9-]+)" data-dns') | ForEach-Object { $_.Groups[1].Value }
Assert-True (($app -join ' ') -ceq (@($catalog.Keys) -join ' ')) 'The app lists other DNS providers than the engine'
Assert-True (($page -join ' ') -ceq (@($catalog.Keys) -join ' ')) 'The key settings list other DNS providers than the engine'

# Requests come from an unelevated program.
foreach ($bad in @{provider='nope'},@{provider=''},@{provider='nextdns';id='12345'},@{provider='nextdns';id="abcdef`n"+'x'},@{provider='controld';id="ab/../c"},@{provider='controld';id="abc';x"},@{provider='custom'},@{provider='nextdns'}) {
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
Set-Dns (Resolve-DnsChoice @{provider='controld-p2'})
Assert-True (!$doh['9.9.9.9'].AutoUpgrade -and !$doh['149.112.112.112'] -and $doh['76.76.2.11']) 'Old provider left behind'
Set-DnsState DnsHealth failing; Set-DnsState DnsCheckedAt ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
Assert-True ((Get-DnsInfo).health -eq 'failing') 'Failure not reported'
$reg.nrpt.GenericDNSServers='100.64.0.1'
Assert-True ((Get-DnsInfo).health -eq 'applying' -and !(Get-DnsInfo).encrypted) 'Obscura rewrote the rule'

# Profiles: apply once, and report a failure without throwing after the VPN has connected.
$ProfileDns=@{provider='adguard'}
Assert-True ((Use-ProfileDns) -eq '' -and $reg.nrpt.GenericDNSServers -like '94.140.*') 'Profile DNS not applied'
$ProfileDns=@{provider='nextdns'}
Assert-True ((Use-ProfileDns 3>$null) -match 'NextDNS profile') 'Profile DNS error lost'
$script:failAdd=$true
Assert-Rejected { Set-Dns (Resolve-DnsChoice @{provider='dns4eu'}) } 'a failed DNS change'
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
