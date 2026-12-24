# Presses every key of the terminal menu and its screens. What a key would do to Windows, Obscura or the registry is only noted.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$body=[scriptblock]::Create([IO.File]::ReadAllText("$root\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd"))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
$menu=@($body.Ast.EndBlock.Statements | Where-Object { $_ -is [Management.Automation.Language.WhileStatementAst] })
Assert-True ($menu.Count -eq 1) 'The menu loop was not found'
$menu=[scriptblock]::Create($menu[0].Extent.Text)

$reg=@{}; $did=[Collections.Generic.List[string]]::new(); $said=[Collections.Generic.List[string]]::new(); $answers=[Collections.Generic.Queue[string]]::new()
$SettingsKey='HKCU:\fake'; $ProfileKey='HKCU:\fake\Profiles'; $StateKey='HKLM:\fake'; $HostNames=@('DataPacket','M247','xtom')
function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($reg.ContainsKey("$LiteralPath|$Name")) { [pscustomobject]@{$Name=$reg["$LiteralPath|$Name"]} } }
function Set-ItemProperty { param($LiteralPath,$Name,$Value) $reg["$LiteralPath|$Name"]=$Value }
function Get-Item { param($Path) $o=[pscustomobject]@{}; $o | Add-Member ScriptMethod GetValueNames { @($reg.Keys -like "$ProfileKey|*" -replace '^.*\|') }; $o }
function Test-Path { param($Path,$LiteralPath) if ($LiteralPath) { [IO.File]::Exists($LiteralPath) } else { $true } }
function New-Item { throw 'made a key' }
function Read-Choice([string]$Prompt) { Assert-True $answers.Count "Asked for more: $Prompt. $($said -match '^WARNING')"; $answers.Dequeue() }
function Write-Host { param($Object,$ForegroundColor) $said.Add([string]$Object) }
function Write-Warning { param($Message) $said.Add("WARNING $Message") }
function Out-Host { process {} }
# What does something, noted with what matters about it
$vpn=[pscustomobject]@{State='connected'; Exit=[pscustomobject]@{id='mullvad-nl-ams-wg-006';provider_id='nl-ams-wg-006';city_name='Amsterdam';country_code='nl'}; Relay=[pscustomobject]@{id='BRU-001';country_code='be'}; LastExit=@{exit=@{}}}
function Get-ObscuraState { $vpn }
function Format-ObscuraState { 'state' }
function Get-LiveRoute { 'Match' }
function Get-HopHosts { @{entry='A';exit='A';owned=$true;ram=$true} }
function Read-RoutePolicy { New-RelayPolicy '' 'GB' }
function Format-DnsState { 'Obscura' }
function Get-DnsInfo { @{provider='obscura';name='Obscura DNS'} }
function Get-KillSwitchState { 'off' }
function Get-NetworkName { 'Home' }
function Invoke-RankAndAct([bool]$WantLocal,[string]$Preset) { $did.Add("rank local=$WantLocal preset=$Preset both=$BothHops avoid=$AvoidCountries city=$([bool]$SameCity) compare=$([bool]$CompareRoutes) split=$([bool]$SeparateCountries) strict=$([bool]$StrictCountries) privacy=$([bool]$PrivacyMode) profile=$ProfileName") }
function Set-RelayPolicy($Policy) { $did.Add("rules only=$($Policy.only) exclude=$($Policy.exclude) entry=$($Policy.relay)") }
function Get-FirewallReport { $did.Add('report') }
function Invoke-LeakCheck { $did.Add('leak') }
function Invoke-Monitor { $did.Add('watch') }
function Invoke-Disconnect { $did.Add('disconnect') }
function Start-ObscuraService {}
function Set-ObscuraTunnel { $did.Add('connect') }
function Wait-ObscuraConnected { $vpn }
function Complete-Connection { $did.Add('complete') }
$killOn=$false
function Get-KillSwitch { @{on=$killOn} }
function Invoke-KillSwitch($Mode,$Lan) { $did.Add("kill $Mode $Lan") }
function Show-DnsMenu { $did.Add('dns') }
function Read-RouteSamples { [pscustomobject]@{time=1766000000000;exit='x';ms=20} }
function Reset-WireGuardKey { $did.Add('key') }
function Invoke-ObscuraService($Command) { $did.Add((ConvertTo-Json $Command -Compress -Depth 5)) }
function Get-ObscuraStatus { [pscustomobject]@{dnsContentBlock=[pscustomobject]@{ad=$true};featureFlags=[pscustomobject]@{tcpTlsTunnel=$true};autoConnect=$false} }
function Get-LanAccess { $false }
function Invoke-ObscuraSetting($Name,$On) { $did.Add("$Name $On") }
function Invoke-ObscuraReconnect { $did.Add('reconnect') }

# One visit to the menu, with these answers, then Q. Returns what was done.
function Use-Menu([string[]]$Keys) {
    $did.Clear(); $said.Clear(); $answers.Clear(); foreach ($k in $Keys+'Q') { $answers.Enqueue($k) }
    & {
        $Control=$true; $Admin=$true; $ObscuraInstalled=$true; $PrivacyMode=$false; $SeparateCountries=$false; $StrictCountries=$false; $SameCity=$false; $CompareRoutes=$false
        $Filter=@{Owned=$false;Provider='';MaxPerCity=2}; $HostSet=ConvertTo-HostSet ''; $ExcludeProvider=''; $country='United Kingdom'; $Where=''; $Action=''; $OriginCode='GB'
        $Policy=Read-RoutePolicy; . $menu
    }
    Assert-True (!$answers.Count) "Keys left over after $($Keys -join ' '): $($answers -join ' ')"
    Assert-True (!($said -match '^WARNING')) "$($Keys -join ' '): $($said -match '^WARNING')"
    return $did -join '; '
}
$plain='both= avoid= city=False compare=False split=False strict=False privacy=False profile='
$cases=[ordered]@{
    '1'="rank local=True preset= $plain"; '2'="rank local=False preset= $plain"
    'A'='rank local=False preset=1 both=Abroad avoid= city=False compare=False split=False strict=False privacy=False profile='
    'X,GB US'='rank local=False preset=1 both=Exclude avoid=GB US city=False compare=False split=False strict=False privacy=False profile='
    'D,2'="rank local=False preset= $($plain.Replace('split=False','split=True'))"; 'E,2'="rank local=False preset= $($plain.Replace('strict=False','strict=True'))"; 'M,2'="rank local=False preset= $($plain.Replace('privacy=False','privacy=True'))"
    'Y'="rank local=False preset=1 $($plain.Replace('city=False','city=True'))"; 'B'="rank local=False preset=T $($plain.Replace('compare=False','compare=True'))"
    'H'=''; 'F,Y'='rules only= exclude=GB entry=; report'; 'F,N'='report'; 'R,BE,GB,'='rules only=BE exclude=GB entry='; 'R,,,BRU-001'='rules only= exclude= entry=BRU-001'; 'C'='rules only= exclude= entry='
    '3,1,3,2,M247,DataPacket,3,3,0,3,4'=''; '4'='dns'; '6'='disconnect'; '7'='leak'; '8'='watch'; 'K,Y'='kill on True'; 'K,N'='kill on False'
}
foreach ($keys in $cases.Keys) { $was=Use-Menu $keys.Split(','); Assert-True ($was -ceq $cases[$keys]) "$keys did: $was`nexpected: $($cases[$keys])" }
$killOn=$true; Assert-True ((Use-Menu 'K') -eq 'kill off ') 'K does not turn it off'; $killOn=$false
$vpn.State='disconnected'; Assert-True ((Use-Menu '6') -eq 'connect; complete') '6 does not connect'; $vpn.State='connected'
$null=Use-Menu 'H'; Assert-True ($said -contains 'Benchmarks' -and $said -contains 'RouteSamples') 'H shows nothing'

# Every key README lists is in the menu
$text=$menu.ToString(); $table=[regex]::Match([IO.File]::ReadAllText("$root\README.md"),'(?s)## Terminal shortcuts.*?\n## ').Value
$listed=@([regex]::Matches($table,'(?m)^\| ([A-Z0-9](?: / [A-Z0-9])?) \|') | ForEach-Object { $_.Groups[1].Value.Split('/').Trim() })
Assert-True ($listed.Count -ge 17) "README lists only $listed"
foreach ($k in $listed) { Assert-True ($text -match "'$k'") "README names the key $k, which the menu does not have" }

# Profiles: connect, save and link, also with the name from before a rename
$reg["$ProfileKey|Trip"]='{"where":"Abroad","countries":"","exclude":"US","relay":{"only":"","exclude":"US"},"privacy":true,"test":false}'
$reg["$SettingsKey|Renamed"]='[{"from":"Travel","to":"Trip"}]'
foreach ($name in 'Trip','travel') { $was=Use-Menu 'P',$name,'2'; Assert-True ($was -match 'preset=1 both=Abroad avoid=US .*privacy=True profile=Trip; rank .*both= avoid= .*privacy=False profile=$') "P with $name did: $was" }
foreach ($name in 'Trip','Travel') {
    $reg["$SettingsKey|Networks"]='[{"network":"Office","profile":"Work"}]'; $null=Use-Menu 'N',$name
    $links=@($reg["$SettingsKey|Networks"] | ConvertFrom-Json | ForEach-Object { $_ })
    Assert-True ($links.Count -eq 2 -and $links[1].network -eq 'Home' -and $links[1].profile -ceq 'Trip') "N with ${name}: $($reg["$SettingsKey|Networks"])"
}
$null=Use-Menu 'N',''; Assert-True ($reg["$SettingsKey|Networks"] -ceq '[{"network":"Office","profile":"Work"}]') "N does not forget: $($reg["$SettingsKey|Networks"])"
$null=Use-Menu 'S','New','Abroad','US','','','N','Y','N','Y','N','N'; $new=$reg["$ProfileKey|New"] | ConvertFrom-Json
Assert-True ($new.where -eq 'Abroad' -and $new.relay.exclude -eq 'US' -and $new.privacy -and $new.separate -and !$new.strict) "S saved: $($reg["$ProfileKey|New"])"
# Maximum privacy asks for nothing but a name. It has what the app has, and never the home country.
$null=Use-Menu 'S','Max','Private'; $max=$reg["$ProfileKey|Max"] | ConvertFrom-Json
Assert-True ($max.where -eq 'Countries' -and $max.owned -and $max.separate -and $max.strict -and $max.privacy -and !$max.test -and $max.dns.provider -eq 'obscura') "Private saved: $($reg["$ProfileKey|Max"])"
$app=[IO.File]::ReadAllText("$root\gui\Private.cs")
foreach ($pair in @('PrivateExits',$max.countries),@('PrivateEntries',$max.relay.only),@('PrivateHosts',$max.hosts)) { Assert-True ($app.Contains("$($pair[0])=`"$($pair[1])`"")) "The app has other $($pair[0]) than $($pair[1])" }
foreach ($code in 'CH','PL','fi') { $at=New-PrivateProfile $code; Assert-True ($code -notin ($at.countries -split ',') -and $code -notin ($at.relay.only -split ',')) "Private uses the home country $code" }
# The list the monitor gives to the keys: read from the registry as it is, and without a name that is in use again.
$list=@(Get-RenamedProfiles); Assert-True ($list.Count -eq 1 -and $list[0].from -eq 'Travel' -and $list[0].to -eq 'Trip') "Renamed: $(ConvertTo-Json $list -Compress)"
$reg["$ProfileKey|Travel"]='{}'; Assert-True (!@(Get-RenamedProfiles).Count) 'A name that is in use again is given to the keys'

# Obscura's settings
$was=Use-Menu '5','2','7','A','K','W','1','L','R',''
foreach ($part in '"setDnsContentBlock"','"tracker":true','"flag":"tcpTlsTunnel"','"active":false','"setAutoConnect":{"enable":true}','key','lan True','reconnect') { Assert-True ($was.Contains($part)) "Settings: $part is missing from $was" }
Assert-True ($reg["$SettingsKey|KeyChange"] -match 'daily') 'The key change was not saved'

# Session history
$keep=$env:LOCALAPPDATA; $temp=Join-Path ([IO.Path]::GetTempPath()) "hopscura-terminal-$PID"
try {
    $env:LOCALAPPDATA=$temp; $null=Use-Menu '9'; Assert-True ($said -match 'No sessions recorded yet') 'No history'
    $null=[IO.Directory]::CreateDirectory("$temp\Hopscura"); $now=[DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    [IO.File]::WriteAllText("$temp\Hopscura\sessions.json","{`"active`":{`"start`":$($now-3700000),`"seen`":$now,`"exit`":`"nl`",`"switches`":1,`"rx`":5e6,`"tx`":1e6,`"events`":[{`"time`":$now,`"from`":`"a`",`"to`":`"b`",`"reason`":`"Timer`"}]},`"history`":[],`"servers`":{`"bad`":{`"until`":$($now+600000)}}}")
    $null=Use-Menu '9'; Assert-True ($said -match '1h 1m  nl  Monitoring' -and $said -match '1 switches   5.0 MB down' -and $said -match 'Timer' -and $said -match 'Skipping bad') "History: $($said -join '|')"
} finally { $env:LOCALAPPDATA=$keep; if ([IO.Directory]::Exists($temp)) { [IO.Directory]::Delete($temp,$true) } }
[Console]::WriteLine('Terminal checks passed')
