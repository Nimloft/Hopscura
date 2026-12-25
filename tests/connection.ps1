# Entry server, same-city switching, WireGuard key changes, local network routes and the port warning.
# Obscura, the registry, the firewall and the routing table are replaced, so nothing on this PC changes.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
$body=[scriptblock]::Create([IO.File]::ReadAllText((Join-Path $folder 'Hopscura.cmd')))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
function Assert-Rejected([scriptblock]$operation,$why) { try { $null=& $operation } catch { return $_.Exception.Message }; throw "Accepted: $why" }
$StateKey='HKLM:\fake'; $SettingsKey='HKCU:\fake'; $ProfileKey='HKCU:\fake\Profiles'; $ObscuraApi='api'; $MullvadApi='hosts'
$reg=@{}
function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($reg.ContainsKey("$LiteralPath|$Name")) { [pscustomobject]@{$Name=$reg["$LiteralPath|$Name"]} } }
function Set-ItemProperty { param($LiteralPath,$Name,$Value) $reg["$LiteralPath|$Name"]=$Value }
function Test-Path { $true }
function Write-Host {}
function Write-Warning($Text) { $script:warned=$Text }
function Write-Status($Stage,$Data) { $script:stage=$Stage; $script:last=$Data }
function Start-Sleep {}
function Test-Cancel {}

# ---- One entry server
$relays=@(@{id='AMS-001';ip_v4='8.8.8.8';country_code='nl';city_code='ams'},@{id='AMS-002';ip_v4='8.8.4.4';country_code='nl';city_code='ams'},@{id='LON-001';ip_v4='1.1.1.1';country_code='gb';city_code='lon'})
$pin=New-RelayPolicy '' '' 'ams-001'
Assert-True (((Get-RelayBlocks $pin $relays | Sort-Object) -join ',') -eq '1.1.1.1,8.8.4.4') 'Every other server must be blocked, also in the same country'
Assert-True ((Assert-Rejected { Get-RelayBlocks (New-RelayPolicy '' '' 'PAR-009') $relays } 'a server that is gone') -match 'PAR-009 is not available') 'Unclear message'
$null=Assert-Rejected { Get-RelayBlocks (New-RelayPolicy '' 'NL' 'AMS-001') $relays } 'an entry server in an avoided country'
foreach ($bad in "AMS-001'",'a b','-x','x',"AMS-001`n",('a'*40)) { $null=Assert-Rejected { New-RelayPolicy '' '' $bad } "entry server $bad" }
Assert-True (!(New-RelayPolicy 'NL' '').ContainsKey('relay')) 'A country filter gained an entry server'
$kept=New-ConnectionPolicy (Get-BasePolicy (New-ConnectionPolicy (New-RelayPolicy '' 'US' 'AMS-001') 'de' $true $true)) 'fr' $true $true
Assert-True ($kept.relay -eq 'AMS-001' -and $kept.exclude -eq 'US,FR') 'The choice was lost when the exit country changed'
$state=@{State='connected';Relay=$relays[0];Exit=@{id='x1';country_code='de'};Transport='quic'}
Assert-True ((Get-RouteVerdict $state $pin 'x1') -eq 'Match') 'The chosen server was refused'
$state.Relay=$relays[1]
Assert-True ((Get-RouteVerdict $state $pin 'x1') -eq 'Entry mismatch') 'Another server in the same city was accepted'
$down=0; $up=@(); $ups=0
& {
    function Get-ObscuraState { $state }
    function Set-ObscuraTunnel($Selector,[bool]$Active,[switch]$RankedExit) { if ($Active) { $script:up+=$Selector.exit.id; if ($moves) { $state.Relay=$relays[0] } } else { $script:down++ } }
    function Wait-ObscuraDisconnected {}
    function Initialize-RelayFilter {}
    $Policy=$pin; $moves=$true
    $null=Connect-ObscuraExit 'x1' 'DE'
    Assert-True ($down -eq 1 -and $up.Count -eq 1) 'The old entry server was kept'
    $state.Relay=$relays[1]; $moves=$false; $script:down=0
    $null=Assert-Rejected { Connect-ObscuraExit 'x1' 'DE' } 'the wrong entry server after connecting'
    Assert-True ($down -eq 2) 'Stayed connected through the wrong entry server'
    # A country filter alone: the same exit again, first through a country that is now avoided, then through one that is fine.
    $Policy=New-RelayPolicy '' 'GB'; $moves=$true; $state.Relay=$relays[2]; $script:down=0
    $null=Connect-ObscuraExit 'x1' 'DE'
    Assert-True ($down -eq 1 -and $state.Relay.country_code -eq 'nl') 'Kept a first hop in an avoided country'
    $script:down=0; $null=Connect-ObscuraExit 'x1' 'DE'
    Assert-True ($down -eq 0) 'Dropped a connection that already followed the rules'
}
# Loading a profile, and using it with a rule for both hops
$reg["$ProfileKey|Pinned"]='{"where":"Abroad","countries":"","exclude":"US","relay":{"only":"","exclude":"US","id":"AMS-001"},"privacy":true,"test":false}'
$reg["$ProfileKey|Plain"]='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false}'
$reg["$ProfileKey|Bad"]='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":"","id":"a;b"},"privacy":true,"test":false}'
& {
    $OriginCode='GB'
    . Select-RouteProfile 'Pinned'; . Use-BothHopPolicy
    Assert-True ($Policy.relay -eq 'AMS-001' -and !$ClearRelayFilter -and $Policy.exclude -match 'GB') 'The profile lost its entry server'
    . Select-RouteProfile 'Plain'
    Assert-True ($ClearRelayFilter -and !$Policy.relay) 'The next profile must clear it'
    . Use-BothHopPolicy
    Assert-True (!$Policy.relay) 'The last profile leaked into this one'
    $null=Assert-Rejected { . Select-RouteProfile 'Bad' } 'a profile with a broken entry server'
    # A key or a script with the name from before a rename. A profile that has that name now comes first.
    $reg["$SettingsKey|Renamed"]='[{"from":"Before","to":"Pinned"},{"from":"Plain","to":"Pinned"},{"from":"Lost","to":"Nowhere"},{"from":"Odd","to":"..\\x"}]'
    . Select-RouteProfile 'before'
    Assert-True ($Policy.relay -eq 'AMS-001' -and $ProfileName -ceq 'Pinned') "The old name of a profile does not work: $ProfileName"
    . Select-RouteProfile 'Plain'
    Assert-True (!$Policy.relay -and $ProfileName -ceq 'Plain') 'An old name won from a profile that exists'
    foreach ($name in 'Lost','Odd','Never') { $why=Assert-Rejected { . Select-RouteProfile $name } "the unknown profile $name"; Assert-True ($why -eq "Unknown profile: $name") "Said: $why" }
    $reg["$SettingsKey|Renamed"]='{'; $why=Assert-Rejected { . Select-RouteProfile 'Before' } 'a broken list'; Assert-True ($why -eq 'Unknown profile: Before') "Said: $why"
    $reg.Remove("$SettingsKey|Renamed")
}
# Written to the machine only after the firewall rule is in place
& {
    function Read-Json { $relays }
    function Get-NetFirewallRule {}
    function Set-RelayRule($Addresses) { $script:rule=@($Addresses) }
    Set-RelayPolicy $pin
    Assert-True ($rule.Count -eq 2 -and ($reg["$StateKey|RelayPolicy"] | ConvertFrom-Json).relay -eq 'ams-001') 'Rule or policy not saved'
    Set-RelayPolicy (New-RelayPolicy '' '')
    Assert-True (!$rule.Count -and !(Read-RoutePolicy).relay) 'Not cleared'
}

# ---- Another server in the same city
$list=@(foreach ($x in 'nl-ams-1','nl-ams-2','nl-rtm-1','de-ber-1') { $a=$x.Split('-'); @{id="x-$x";provider_id=$x;country_code=$a[0];city_code=$a[1];city_name=$a[1]} })
function Read-Json($Url) {
    switch ($Url) {
        'api/relays' { return $relays }
        'api/exits2' { return @{exits=$list} }
        'hosts' { return @{wireguard=@{relays=@($list | ForEach-Object { @{hostname=$_.provider_id;active=$true;ipv4_addr_in='9.9.9.9'} })}} }
    }
    throw "Unexpected request $Url"
}
function Read-LocalList {}
function Get-PhysicalAdapter { throw 'No direct probes allowed' }
function Get-IpCountry { throw 'No location lookup allowed' }
function Get-KillSwitch { @{on=$false; lan=$true} }
function Get-ObscuraState { $now }
function Invoke-ConnectExit($Row) { $script:picked=$Row.Exit.ID }
function Invoke-ExitTest { throw 'A switch within the city must not test every exit' }
$now=@{State='connected';Exit=@{id='x-nl-ams-1';provider_id='nl-ams-1';country_code='nl';city_code='ams';city_name='ams'}}
$Policy=New-RelayPolicy '' ''; $Top=5; $Filter=@{MaxPerCity=2}; $Origin=@{EnglishName='UK'}; $OriginCode='GB'; $Control=$true
$IncludeSet=ConvertTo-CountrySet '' 'x'; $ExcludeSet=ConvertTo-CountrySet '' 'x'; $SameCity=$true
foreach ($origin in 'GB','NL') {                # Also when the exit is in the home country, whatever the request says.
    $OriginCode=$origin; $picked=''
    Invoke-RankAndAct $false 'T'
    Assert-True ($picked -eq 'x-nl-ams-2') "Moved to '$picked' with home $origin"
}
$OriginCode='GB'; $picked=''
$now.Exit=@{id='x-nl-rtm-1';provider_id='nl-rtm-1';country_code='nl';city_code='rtm';city_name='Rotterdam'}
Assert-True ((Assert-Rejected { Invoke-RankAndAct $false '1' } 'a city with one server') -match 'No other server in' -and !$picked) 'Left the city, or an unclear message'
$now.Exit=@{id='x-nl-ams-1';country_code='nl';city_code='ams'}; $ExcludeSet=ConvertTo-CountrySet 'NL' 'x'
$null=Assert-Rejected { Invoke-RankAndAct $false '1' } 'a country the profile never uses'
$ExcludeSet=ConvertTo-CountrySet '' 'x'; $now.State='disconnected'
Assert-True ((Assert-Rejected { Invoke-RankAndAct $false '1' } 'no connection') -match 'Connect first') 'Unclear message when disconnected'
$SameCity=$false
# With separate countries, an exit in the entry server's own country can never work.
$Policy=$pin; $PrivacyMode=$true; $SeparateCountries=$true
Assert-True (((Get-Ranking $false).Best.Exit.Code -join '') -eq 'DE') 'Ranked an exit in the entry country'
$SeparateCountries=$false; $Policy=New-RelayPolicy '' '' 'PAR-009'
Assert-True ((Assert-Rejected { Get-Ranking $false } 'a missing entry server') -match 'PAR-009') 'Unclear message'

# ---- WireGuard key
$sent=@(); $broken=$false
function Invoke-ObscuraService($Command) { $script:sent+=@($Command.Keys)[0]; if ($broken) { throw 'service gone' } }
function Set-Mode($Mode) { $reg["$SettingsKey|KeyChange"]=$Mode; $script:sent=@(); $script:KeyFresh=$false }
Set-Mode ''; Update-WireGuardKey; Update-WireGuardKey -Idle; Assert-True (!$sent.Count) 'Changed without being asked'
Set-Mode 'evil'; Update-WireGuardKey; Assert-True (!$sent.Count) 'Accepted an unknown choice'
Set-Mode 'connect'; Update-WireGuardKey -Idle; Assert-True (!$sent.Count) 'Changed with no connection being made'
Update-WireGuardKey; Update-WireGuardKey; Assert-True ($sent.Count -eq 1) 'A test of several exits must use one key'
Set-Mode '"daily"'; Update-WireGuardKey -Idle; Update-WireGuardKey; Assert-True (!$sent.Count) 'Changed twice in one day'
$reg["$StateKey|KeyChanged"]=[string]([DateTimeOffset]::UtcNow.AddHours(-25).ToUnixTimeMilliseconds())
Update-WireGuardKey -Idle; Update-WireGuardKey -Idle; Assert-True ($sent.Count -eq 1) 'Daily change'
$reg["$StateKey|KeyChanged"]=[string]([DateTimeOffset]::UtcNow.AddDays(9).ToUnixTimeMilliseconds())
$sent=@(); Update-WireGuardKey; Assert-True ($sent.Count -eq 1) 'A clock that was set back stopped the changes'
Set-Mode 'connect'; $broken=$true; $warned=''; Update-WireGuardKey
Assert-True ($warned -match 'service gone') 'A failed key change must not stop the connection, or go unmentioned'
$broken=$false
# The order that matters: rules, key, tunnel.
& {
    $script:sent=@(); $script:KeyFresh=$false; $script:RelayReady=$true
    Set-ObscuraTunnel @{exit=@{id='x1'}} $true -RankedExit
    Assert-True (($sent -join ',') -eq 'rotateWgKey,setTunnelArgs') "Order: $sent"
    $script:sent=@(); $script:KeyFresh=$false
    Set-ObscuraTunnel $null $false
    Assert-True (($sent -join ',') -eq 'setTunnelArgs') 'Changed the key when disconnecting'
}

# ---- Local networks behind the router
$table=[Collections.Generic.List[object]]::new(); $router=[pscustomobject]@{Index=7; Hop='192.168.1.1'}
function Get-PhysicalAdapter { $router }
function Get-NetRoute { param($AddressFamily,$DestinationPrefix,$PolicyStore,$ErrorAction) $table | Where-Object { $_.DestinationPrefix -in $DestinationPrefix } }
function New-NetRoute { param($DestinationPrefix,$InterfaceIndex,$NextHop,$RouteMetric,$PolicyStore,$ErrorAction)
    Assert-True ($PolicyStore -eq 'ActiveStore') 'The route would survive a restart'
    $table.Add([pscustomobject]@{DestinationPrefix=$DestinationPrefix; ifIndex=$InterfaceIndex; NextHop=$NextHop; RouteMetric=$RouteMetric}) }
function Remove-NetRoute { param($DestinationPrefix,$InterfaceIndex,$NextHop,$PolicyStore,[switch]$Confirm,$ErrorAction)
    $gone=@($table | Where-Object { $_.DestinationPrefix -eq $DestinationPrefix -and $_.ifIndex -eq $InterfaceIndex -and $_.NextHop -eq $NextHop }); foreach ($g in $gone) { $null=$table.Remove($g) } }
Sync-LanRoutes $true; Assert-True (!$table.Count) 'Added routes while off'
$now.State='connected'
Invoke-ObscuraSetting 'lan' $true
Assert-True ($table.Count -eq 3 -and $stage -eq 'obscura' -and (Get-LanAccess)) 'Did not turn on'
Assert-True (!@($table | Where-Object { [int]($_.DestinationPrefix -split '/')[1] -lt 8 }).Count) 'A route as wide as the VPN''s own'
Sync-LanRoutes $true; Assert-True ($table.Count -eq 3) 'Added twice'
$router=[pscustomobject]@{Index=9; Hop='10.0.0.1'}; Sync-LanRoutes $true
Assert-True ($table.Count -eq 3 -and !@($table | Where-Object ifIndex -NE 9).Count) 'Did not follow the PC to another network'
Sync-LanRoutes $false; Assert-True (!$table.Count) 'Left behind after disconnecting'
$table.Add([pscustomobject]@{DestinationPrefix='10.0.0.0/8'; ifIndex=3; NextHop='10.9.9.9'; RouteMetric=1})
Sync-LanRoutes $true; Assert-True (@($table | Where-Object DestinationPrefix -EQ '10.0.0.0/8').Count -eq 1 -and $table.Count -eq 3) 'Replaced a route somebody else made'
Invoke-ObscuraSetting 'lan' $false; Assert-True ($table.Count -eq 1 -and $table[0].NextHop -eq '10.9.9.9') 'Removed a route somebody else made'
$table.Clear(); $reg["$StateKey|LanAccess"]='1'
foreach ($none in $null,[pscustomobject]@{Index=7; Hop='0.0.0.0'}) { $router=$none; Sync-LanRoutes $true; Assert-True (!$table.Count) 'Added a route without a router' }
$router=[pscustomobject]@{Index=7; Hop='192.168.1.1'}
function Get-KillSwitch { @{on=$true; lan=$false} }
Invoke-ObscuraSetting 'lan' $true; Assert-True ($last.text -match 'kill switch still blocks') 'Did not mention the kill switch'

# ---- The port, from Obscura's log
$ServiceLog=Join-Path ([IO.Path]::GetTempPath()) "hopscura-test-$PID.ndjson"
Remove-Item Function:Test-Path
try {
    $line='{{"timestamp":"2026-12-22T10:00:0{0}Z","level":"INFO","message":"selected relay","message_id":"Xdbn2PYb","relay.id":"{1}","relay.port":{2},"relay.rtt_ms":"12"}}'
    [IO.File]::WriteAllLines($ServiceLog,[string[]]@(($line -f 1,'AMS-001',443),($line -f 2,'AMS-002',53)))
    $race=Get-LastRelayRace; Assert-True ($race.Chosen -eq 'AMS-002' -and $race.Port -eq 53) 'Port not read'
    [IO.File]::WriteAllText($ServiceLog,'{"timestamp":"2026-12-22T10:00:01Z","message_id":"Xdbn2PYb","relay.id":"AMS-001"}')
    Assert-True ($null -eq (Get-LastRelayRace).Port) 'An older log must not give a port'
} finally { Remove-Item -LiteralPath $ServiceLog -ErrorAction SilentlyContinue }

# A long log is read from the end, across the 1 MB edges, and not past the time asked for.
$filler='{"timestamp":"2026-12-22T10:00:0%Z","message":"'+('x'*190)+'"}'
foreach ($after in 0,5200,9000) {
    try {
        $race=@(($filler.Replace('%','0')),'{"timestamp":"2026-12-22T10:00:01Z","message_id":"eech6Ier"}','{"timestamp":"2026-12-22T10:00:01Z","message":"relay AMS-001 port 53 min rtt is 12ms"}') + @(1..4700 | ForEach-Object { $filler.Replace('%','1') }) + ($line -f 2,'AMS-001',50000)
        [IO.File]::WriteAllLines($ServiceLog,[string[]]((@(1..6000 | ForEach-Object { $filler.Replace('%','0') })) + $race + @(1..($after+1) | ForEach-Object { $filler.Replace('%','3') })))
        $got=Get-LastRelayRace
        Assert-True ($got.Port -eq 50000 -and $got.Relays.Count -eq 1 -and $got.Relays[0].Ms -eq 12) "Lost the race $after lines from the end"
        Assert-True (!(Get-LastRelayRace ([datetime]'2026-12-22T10:00:03Z').ToLocalTime())) 'Returned an older race than asked for'
    } finally { Remove-Item -LiteralPath $ServiceLog -ErrorAction SilentlyContinue }
}

# ---- Connections opened before the VPN
$programs=@{10='chrome';11='obscura'}
$open=@(foreach ($c in @('192.168.1.20','1.1.1.1','Established',10,'yes'),@('192.168.1.20','1.1.1.1','Established',11,'the tunnel itself'),@('192.168.1.20','1.1.1.1','Established',12,'a program with no name'),
    @('10.171.0.2','1.1.1.1','Established',10,'inside the VPN'),@('192.168.1.20','192.168.1.5','Established',10,'a printer'),@('192.168.1.20','172.20.0.4','Established',10,'private'),@('192.168.1.20','100.100.1.1','Established',10,'private'),
    @('192.168.1.20','172.32.0.4','Established',10,'yes'),@('192.168.1.20','100.128.0.1','SynSent',10,'yes'),@('192.168.1.20','8.8.8.8','Listen',10,'a listener'),@('192.168.1.20','8.8.8.8','TimeWait',10,'already closed')) {
    [pscustomobject]@{LocalAddress=$c[0];RemoteAddress=$c[1];State=$c[2];OwningProcess=$c[3];What=$c[4]} })
$chosen=@(Select-OutsideConnection $open '192.168.1.20' $programs)
Assert-True ($chosen.Count -eq 3 -and !@($chosen | Where-Object What -NE 'yes').Count) "Would close: $($chosen.What -join ', ')"
& {
    function Get-OpenConnection { $open }
    function Get-Process { [pscustomobject]@{Id=10;ProcessName='chrome'} }
    function Close-Connection($Connection) { $script:cut+=$Connection.RemoteAddress; 5 }
    $router=[pscustomobject]@{IP='192.168.1.20'}; $script:cut=@()
    Close-OutsideConnection
    Assert-True ($cut.Count -eq 3) 'Did not close them, or a failure stopped it'
    $router=$null; $script:cut=@(); Close-OutsideConnection
    Assert-True (!$cut.Count) 'Closed connections without a network'
}
# The real Windows call, on a connection of our own inside this PC. Without administrator rights Windows refuses it.
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0); $listener.Start()
try {
    $client=[Net.Sockets.TcpClient]::new('127.0.0.1',$listener.LocalEndpoint.Port); $end=$client.Client.LocalEndPoint
    $mine=@(Get-OpenConnection | Where-Object { $_.LocalPort -eq $end.Port -and $_.RemotePort -eq $listener.LocalEndpoint.Port })
    Assert-True ($mine.Count -eq 1 -and $mine[0].State -eq 'Established' -and $mine[0].LocalAddress -eq '127.0.0.1' -and $mine[0].RemoteAddress -eq '127.0.0.1' -and $mine[0].OwningProcess -eq $PID) 'Windows'' list was read wrong'
    $code=Close-Connection ([pscustomobject]@{LocalAddress='127.0.0.1';LocalPort=$end.Port;RemoteAddress='127.0.0.1';RemotePort=$listener.LocalEndpoint.Port})
    Assert-True ($code -in 0,5,317) "Windows returned $code"
} finally { $client.Dispose(); $listener.Stop() }

# ---- A new entry server for the same exit
$list=@(@{id='AMS-001';ip_v4='8.8.8.8';country_code='nl';city_name='Amsterdam'},@{id='AMS-002';ip_v4='8.8.4.4';country_code='nl';city_name='Amsterdam'},@{id='LON-001';ip_v4='1.1.1.1';country_code='gb';city_name='London'})
$next=Get-NewEntryPolicy (New-RelayPolicy '' 'GB') 'AMS-001' $list
Assert-True ($next.skip -eq 'AMS-001' -and $next.exclude -eq 'GB' -and ((Get-RelayBlocks $next $list | Sort-Object) -join ',') -eq '1.1.1.1,8.8.8.8') 'The entry server in use is still allowed, or a rule was lost'
$next.strict=$true; $next.split=$true; $next.exitCountry='de'
$again=Get-NewEntryPolicy ([pscustomobject]$next) 'AMS-002' $list
Assert-True ($again.skip -eq 'AMS-002' -and $again.strict -and $again.split -and $again.exitCountry -eq 'de') 'Did not start over once every server was skipped, or lost strict mode'
Assert-True ((Get-NewEntryPolicy ([pscustomobject]@{only='';exclude='';skip='AMS-001'}) 'AMS-002' $list).skip -eq 'AMS-001,AMS-002') 'Went straight back to the one before'
Assert-True ((Assert-Rejected { Get-NewEntryPolicy (New-RelayPolicy '' '' 'AMS-001') 'AMS-001' $list } 'a profile with one entry server') -match 'always use entry server AMS-001') 'Unclear message'
Assert-True ((Assert-Rejected { Get-NewEntryPolicy (New-RelayPolicy 'GB' '') 'LON-001' $list } 'no other server') -match 'No other entry server') 'Unclear message'
# The job itself: what is set, in what order, and what happens when Obscura finds nothing.
& {
    function Read-Json { $script:order+='list'; $list }
    function Read-RoutePolicy { $saved }
    function Set-RelayPolicy($Policy,$List) { Assert-True ($List.Count -eq 3) 'Would read the list again with the VPN down'; $script:order+="rules:$($Policy.skip)" }
    function Set-ObscuraTunnel($Selector,[bool]$Active,[switch]$RankedExit) { $script:order+=$(if ($Active) { "up:$($Selector.exit.id)" } else { 'down' }) }
    function Wait-ObscuraDisconnected { if ($stop) { $script:stop=$false; throw [OperationCanceledException]::new('Cancelled.') } }
    function Wait-ObscuraConnected($ExitId) { if ($script:fails-- -gt 0) { throw 'nothing answered' }; $now }
    function Get-ObscuraState { $now }
    function Read-LocalText { '{"exit":"x1","profile":"Travel","owned":true}' }
    function Complete-Connection($Id) { $script:made="$Id $ProfileName"; $script:own=$Filter.Owned }
    $saved=[pscustomobject]@{only='';exclude=''}
    $now=[pscustomobject]@{State='connected';Relay=[pscustomobject]$list[0];Exit=[pscustomobject]@{id='x1';provider_id='de-fra-wg-001';city_name='Frankfurt';country_code='de'};Transport='quic'}
    $script:order=@(); $script:fails=0; $script:stop=$false
    Invoke-NewEntry
    Assert-True (($order -join ' ') -eq 'list rules:AMS-001 down up:x1') "Order: $order"
    Assert-True ($made -eq 'x1 Travel' -and $stage -eq 'connected' -and $last.entry -and $last.exit -eq 'x1') 'The profile or the exit was lost'
    Assert-True ($own -eq $true) 'A new entry forgot which servers are allowed'
    $script:order=@(); $script:fails=1
    Assert-True ((Assert-Rejected { Invoke-NewEntry } 'a failed move') -match 'old rules are back. nothing answered') 'Unclear message'
    Assert-True (($order -join ' ') -eq 'list rules:AMS-001 down up:x1 rules: down up:x1') "Did not go back: $order"
    $script:order=@(); $script:fails=0; $script:stop=$true
    try { Invoke-NewEntry; $how='' } catch { $how=$_.Exception.GetType().Name }
    Assert-True ($how -eq 'OperationCanceledException' -and $order[-1] -eq 'up:x1' -and $order[-3] -eq 'rules:') "Cancelling: $how $order"
    $now.State='disconnected'; $script:order=@(); $null=Assert-Rejected { Invoke-NewEntry } 'a new entry while disconnected'; Assert-True (!$order.Count) 'Did something while disconnected'
}
# The skipped server counts for that connection only.
& {
    function Set-RelayPolicy($Policy) { $script:applied+=,$Policy }
    foreach ($case in @{saved='{"only":"","exclude":"","skip":"AMS-001"}';want=1},@{saved='{"only":"","exclude":""}';want=0}) {
        $reg["$StateKey|RelayPolicy"]=$case.saved; $script:applied=@(); $script:RelayReady=$false; $script:DropSkip=$false; $ClearRelayFilter=$false
        $Policy=Read-NextPolicy; Initialize-RelayFilter; Initialize-RelayFilter
        Assert-True ($applied.Count -eq $case.want -and !$Policy.skip) "Applied $($applied.Count) times for $($case.saved)"
    }
    $reg.Remove("$StateKey|RelayPolicy")
}
# What Obscura measured, for the list in the app
& {
    $script:kept='[{"id":"PAR-002","ms":14,"t":'+([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-1000)+'},{"id":"AMS-001","ms":99,"t":1},{"id":"OLD-001","ms":5,"t":1}]'
    function Read-LocalList { $kept | ConvertFrom-Json | ForEach-Object { $_ } }
    function Save-LocalValue($Name,$Value) { $script:kept=$Value }
    Save-EntryTimings ([pscustomobject]@{Time=[datetime]::Now;Relays=@([pscustomobject]@{Relay='AMS-001';Ms=12},[pscustomobject]@{Relay='a b';Ms=1})})
    $rows=@($kept | ConvertFrom-Json | ForEach-Object { $_ })
    Assert-True ((@($rows | ForEach-Object { "$($_.id)=$($_.ms)" }) -join ',') -eq 'AMS-001=12,PAR-002=14') "Timings: $kept"
}

# ---- The monitor rests only when nothing needs it, and wakes at once
$calm=@{pending=$null;rotateAt=$null}; $steady=[pscustomobject]@{State='connected';Version='v1'}; $at=[datetime]::Now
Assert-True (Test-Calm $steady $false $calm 'on' $false $at) 'Never rests'
Assert-True (!(Test-Calm $null $false $calm 'on' $false $at) -and !(Test-Calm ([pscustomobject]@{State='connecting';Version='v1'}) $false $calm 'on' $false $at) -and !(Test-Calm ([pscustomobject]@{State='connected';Version=''}) $false $calm 'on' $false $at)) 'Rests without a steady state'
Assert-True (!(Test-Calm $steady $true $calm 'on' $false $at) -and !(Test-Calm $steady $false $calm 'on' $true $at) -and !(Test-Calm $steady $false $calm 'ready' $false $at) -and !(Test-Calm $steady $false @{pending=@{app='x'}} 'on' $false $at)) 'Rests while something is waiting'
$soon=[DateTimeOffset]::new($at.AddMinutes(5)).ToUnixTimeMilliseconds(); $later=[DateTimeOffset]::new($at.AddHours(2)).ToUnixTimeMilliseconds()
Assert-True (!(Test-Calm $steady $false @{rotateAt=$soon} 'on' $false $at) -and (Test-Calm $steady $false @{rotateAt=$later} 'on' $false $at)) 'A coming exit change needs every second'
& {
    function New-Watch($Version,$Read) { $w=@{version=$Version;closed=0;read=$Read;clock=[Diagnostics.Stopwatch]::StartNew()}; $w.pipe=[pscustomobject]@{Owner=$w}; $w.pipe | Add-Member ScriptMethod Dispose { $this.Owner.closed++ }; $w }
    $open=[Threading.Tasks.TaskCompletionSource[int]]::new(); $script:opened=0
    function Open-StatusWatch($Version) { $script:opened++; if ($refuse) { throw 'no pipe' }; New-Watch $Version $open.Task }
    $clock=[Diagnostics.Stopwatch]::StartNew(); $w=Wait-StatusChange $null 'v1' 0.6
    Assert-True ($w -and $clock.ElapsedMilliseconds -ge 550 -and !$w.closed) 'Did not rest, or closed a request that is still open'
    $same=Wait-StatusChange $w 'v1' 0.3; Assert-True ($opened -eq 1 -and $same.version -eq 'v1') 'Asked again without need'
    $null=Wait-StatusChange $w 'v2' 0.3; Assert-True ($opened -eq 2 -and $w.closed -eq 1) 'Kept waiting on an old version'
    $done=[Threading.Tasks.TaskCompletionSource[int]]::new(); $done.SetResult(4); $w=New-Watch 'v2' $done.Task
    $clock.Restart(); Assert-True ($null -eq (Wait-StatusChange $w 'v2' 3) -and $clock.ElapsedMilliseconds -lt 1500 -and $w.closed -eq 1) 'Slept through a change'
    $refuse=$true; Assert-True ($null -eq (Wait-StatusChange $null 'v1' 3)) 'A refused request must fall back to one look a second'
}

# ---- Going back after a stopped test or a cancelled connection, with no internet and strict rules
& {
    $rules='{"only":"NL","exclude":"GB","split":true,"strict":true,"exitCountry":"DE","baseOnly":"","baseExclude":""}'
    $machine=@{}; $cancelNow=$false; $downAt=0
    function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) if ($machine.ContainsKey([string]$Name)) { [pscustomobject]@{$Name=$machine[$Name]} } }
    function Set-ItemProperty { param($LiteralPath,$Name,$Value) $machine[$Name]=$Value }
    function Test-Path { $true }
    function Read-Json { throw 'offline' }
    function Get-NetFirewallRule { if ($machine.blocked) { 'rule' } }
    function Get-NetFirewallAddressFilter { param([Parameter(ValueFromPipeline)]$Rule) process { [pscustomobject]@{RemoteAddress=@($machine.blocked)} } }
    function Set-RelayRule($Addresses) { if ($noFirewall) { throw 'firewall' }; $machine.blocked=@($Addresses) }
    function Get-ObscuraState { [pscustomobject]@{State=$vpn.state;Exit=$vpn.exit;Relay=@{id='AMS-001';country_code='nl'};Transport='quic';TunnelArgs=@{exit=@{exit=@{id=$vpn.exit.id}}}} }
    function Invoke-ObscuraService($Command) {
        $to=$Command.setTunnelArgs; $script:sent+=$(if ($to.active) { [string]$to.args.exit.exit.id } else { 'off' })
        $vpn.state=if (!$to.active) { 'disconnected' } elseif ($to.args.exit.exit.id -eq 'old-exit') { 'connected' } else { 'connecting' }
        if ($to.active) { $vpn.exit=@{id=$to.args.exit.exit.id;country_code='de'} }
    }
    function Update-WireGuardKey {}
    function Close-OutsideConnection {}
    foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Invoke-ConnectExit','Invoke-ExitTest'},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
    $Rounds=1; $PerVisit=2; $SpeedMB=0; $CompareRoutes=$false
    function Test-Cancel { if ($CancelFile -and $vpn.state -eq 'connecting') { throw [OperationCanceledException]::new('Cancelled.') } }
    $row=[pscustomobject]@{Total=$null;Exit=[pscustomobject]@{ID='new-exit';Server='new';City='x';Code='FR'}}
    # The new exit gets other rules, as it does for real.
    function Connect-ObscuraExit { $Policy=New-RelayPolicy '' 'FR'; Set-RelayPolicy $Policy $relays; $script:RelayReady=$true; Set-ObscuraTunnel @{exit=@{id='new-exit'}} $true -RankedExit; Wait-ObscuraConnected 'new-exit' }
    foreach ($case in 'cancel','test','firewall') {
        $machine.Clear(); $machine.RelayPolicy=$rules; $machine.blocked=@('1.1.1.1'); $script:sent=@(); $noFirewall=$false
        $vpn=@{state='connected';exit=@{id='old-exit';country_code='de'}}; $CancelFile='cancel'; $Policy=New-RelayPolicy '' ''
        $why=if ($case -eq 'cancel') { Assert-Rejected { Invoke-ConnectExit $row } 'a cancelled connection' }
        else {
            function Test-Cancel { if ($CancelFile -and $sent.Count) { $script:noFirewall=($case -eq 'firewall'); Set-Variable noFirewall ($case -eq 'firewall') -Scope 1; throw [OperationCanceledException]::new('Cancelled.') } }
            Assert-Rejected { Invoke-ExitTest @($row) } 'a stopped test'
        }
        Assert-True ($why -eq 'Cancelled.') "$case hid the reason: $why"
        Assert-True ($sent[-1] -eq 'old-exit' -and $vpn.state -eq 'connected') "$case left the VPN on: $($sent -join ',')"
        if ($case -ne 'firewall') { Assert-True (($machine.RelayPolicy | ConvertFrom-Json).exitCountry -eq 'DE' -and "$($machine.blocked)" -eq '1.1.1.1') "$case did not put the rules back" }
    }

    # ---- A connection that fails by itself
    function Wait-ObscuraDisconnected { $script:sent+='waited' }
    function Connect-ObscuraExit {
        if ($case -eq 'early') { throw 'Strict mode blocked it.' }
        $Policy=New-RelayPolicy '' 'FR'; Set-RelayPolicy $Policy $relays; $script:RelayReady=$true
        Set-ObscuraTunnel @{exit=@{id='new-exit'}} $true -RankedExit
        if ($case -eq 'refused') { $vpn.state='connected' }
        if ($case -eq 'lost') { $script:lost=$true }
        throw 'It did not connect.'
    }
    function Restore-ObscuraTunnel($Saved) { if (!$lost) { Set-ObscuraTunnel @{exit=@{id=$Saved.ExitId}} $true -RankedExit } }
    foreach ($case in 'failed','refused','lost','early','first') {
        $machine.Clear(); $machine.RelayPolicy=$rules; $machine.blocked=@('1.1.1.1'); $script:sent=@(); $script:lost=$false; $noFirewall=$false
        $vpn=@{state=$(if ($case -eq 'first') { 'disconnected' } else { 'connected' });exit=@{id='old-exit';country_code='de'}}; $CancelFile=''; $Policy=New-RelayPolicy '' ''
        $why=Assert-Rejected { Invoke-ConnectExit $row } 'a failed connection'
        $expect=@{failed='It did not connect. Your earlier connection is back.'; refused='It did not connect. Your earlier connection is back.'
            lost='It did not connect. Your earlier connection could not be put back. Connect again.'; early='Strict mode blocked it.'; first='It did not connect.'}[$case]
        Assert-True ($why -eq $expect) "$case said: $why"
        $steps=@{failed='new-exit,old-exit'; refused='new-exit,waited,old-exit'; lost='new-exit'; early=''; first='new-exit'}[$case]
        Assert-True (($sent -join ',') -eq $steps) "$case took other steps: $($sent -join ',')"
        if ($case -in 'failed','refused','lost') { Assert-True (($machine.RelayPolicy | ConvertFrom-Json).exitCountry -eq 'DE' -and "$($machine.blocked)" -eq '1.1.1.1') "$case did not put the rules back" }
    }
}

# ---- Cancelling while the last exit of a test is measured, also when that exit would win
& {
    foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Invoke-ExitTest'},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
    function Save-ObscuraTunnel { 'before' }
    function Undo-Connection($Saved) { $script:undone=$Saved }
    function Get-UndoProblem {}
    function Connect-ObscuraExit($Id) { $script:here=$Id; Get-ObscuraState }
    function Get-ObscuraState { [pscustomobject]@{State='connected';Exit=@{id=$here;country_code='fr'};Relay=@{id='AMS-001';country_code='nl'};Transport='quic'} }
    function Get-TunnelSource { 'mock' }
    function Read-TunnelSample { if ($here -eq 'last' -and $press) { $script:pressed=$true }; [pscustomobject]@{Ms=$(if ($here -eq $fast) { 10 } else { 50 });Loc='fr'} }
    function Test-Cancel { if ($pressed) { throw [OperationCanceledException]::new('Cancelled.') } }
    function Complete-Connection($Id) { $script:kept=$Id }
    function Add-Benchmark {}
    function Get-LastRelayRace {}
    function Use-ProfileDns {}
    function Out-Host {}
    $Rounds=1; $PerVisit=2; $SpeedMB=0; $CompareRoutes=$false; $CompareSpeed=$false
    $rows=@(foreach ($id in 'first','last') { [pscustomobject]@{Exit=[pscustomobject]@{ID=$id;Server=$id;City='x';Code='FR'}} })
    foreach ($fast in 'last','first') {
        $script:kept=''; $script:undone=''; $script:pressed=$false; $press=$false
        Invoke-ExitTest $rows
        Assert-True ($kept -eq $fast -and !$undone) "A whole test must keep the fastest exit, not '$kept'"
        $script:kept=''; $press=$true
        $why=Assert-Rejected { Invoke-ExitTest $rows } "cancelling during the last visit, with '$fast' in front"
        Assert-True ($why -eq 'Cancelled.' -and $undone -eq 'before' -and !$kept) "Cancelled, but kept '$kept': $why"
    }
}

# ---- Obscura's service hung while Windows started. Only a request to connect starts it.
& {
    $source=[regex]::Match($body.ToString(),'(?s)function Start-ObscuraService.*?\n}').Value.Replace('[Diagnostics.Stopwatch]::StartNew()','(New-TestClock)')
    . ([scriptblock]::Create($source))
    function New-TestClock { New-Object psobject | Add-Member -PassThru ScriptProperty Elapsed { [timespan]::FromSeconds($script:pc.seconds) } }
    function Start-Sleep { param($Milliseconds) $pc.seconds+=$Milliseconds/1000 }
    function Test-Cancel { if ($pc.cancelAt -and $pc.seconds -ge $pc.cancelAt) { throw [OperationCanceledException]::new('Cancelled.') } }
    # Status changes when its time comes. 'plan' is what each start leads to.
    function Get-Service { param($Name,$ErrorAction)
        if ($pc.status -eq 'missing') { return }
        if ($pc.next -and $pc.seconds -ge $pc.next[0]) { $pc.status=$pc.next[1]; $pc.next=$null }
        [pscustomobject]@{Status=$pc.status;StartType=$pc.type} | Add-Member -PassThru ScriptMethod Start {
            $p=$script:pc; $does=@($p.plan)[$p.starts]; $p.starts++
            if ($does -eq 'refuse') { throw 'Access is denied' }
            $p.status='StartPending'; $p.next=if ($does -eq 'hang') { @(($p.seconds+30),'Stopped') } else { @(($p.seconds+2),'Running') }
        }
    }
    function Get-ObscuraStatus { if ($pc.status -ne 'Running' -or $pc.seconds -lt $pc.answers) { throw 'The Obscura VPN service is not responding.' } }
    function Try-Service([hashtable]$Now) {
        $script:pc=@{status='Stopped';type='Automatic';plan=@('work');starts=0;seconds=0.0;next=$null;answers=0;cancelAt=0}; foreach ($k in $Now.Keys) { $pc[$k]=$Now[$k] }
        $script:stage=''; try { Start-ObscuraService; '' } catch { $_.Exception.Message }
    }
    Assert-True (!(Try-Service @{status='Running'}) -and !$pc.starts -and !$stage) 'A service that works must be left alone'
    Assert-True (!(Try-Service @{status='missing'}) -and !$pc.starts) 'Without Obscura there is nothing to start'
    Assert-True (!(Try-Service @{}) -and $pc.starts -eq 1 -and $stage -eq 'service') 'A stopped service was not started'
    Assert-True (!(Try-Service @{status='StartPending';next=@(19,'Running')}) -and !$pc.starts) 'A slow start must get its time'
    Assert-True (!(Try-Service @{status='Running';answers=15}) -and !$pc.starts -and $pc.seconds -ge 15) 'Did not wait until Obscura answers'
    Assert-True (!(Try-Service @{status='StartPending';next=@(30,'Stopped')}) -and $pc.starts -eq 1) 'A service that hung was not started again'
    Assert-True (!(Try-Service @{plan=@('hang','work')}) -and $pc.starts -eq 2) 'One more try is allowed'
    Assert-True ((Try-Service @{plan=@('hang','hang','work')}) -match 'did not start' -and $pc.starts -eq 2) 'Must give up after two tries'
    Assert-True ((Try-Service @{plan=@('refuse','refuse')}) -match 'did not start.*Access is denied') 'The reason is missing'
    Assert-True ((Try-Service @{type='Disabled'}) -match 'disabled in Windows' -and !$pc.starts) 'A disabled service must stay off'
    Assert-True ((Try-Service @{status='Running';answers=999}) -match 'did not start' -and $pc.seconds -lt 80) 'Waited too long'
    Assert-True ((Try-Service @{plan=@('hang');cancelAt=3}) -eq 'Cancelled.' -and $pc.seconds -lt 5) 'Cancel was ignored'
}
# Connecting starts it before anything else. Ranking only, and moving within a city, do not.
& {
    function Start-ObscuraService { $script:did+='service' }
    function Get-Ranking { $script:did+='rank'; @{Best=@(@{Exit=@{ID='x1'}})} }
    function Invoke-ConnectExit { $script:did+='connect' }
    function Invoke-ExitTest { $script:did+='test' }
    function Get-ObscuraState { @{State='connected';Exit=@{id='x1';city_name='x'}} }
    function Get-KillSwitch { @{on=$false} }
    function Read-Choice { $answer }
    $Control=$true; $PrivacyMode=$true; $ProfileName=''; $BothHops=''; $StrictCountries=$false; $CompareRoutes=$false; $SameCity=$false; $HostSet=ConvertTo-HostSet ''
    $script:did=@(); Invoke-RankAndAct $false '1'; Assert-True (($did -join ',') -eq 'service,rank,connect') "Connect: $did"
    $script:did=@(); $CompareRoutes=$true; Invoke-RankAndAct $false ''; Assert-True (($did -join ',') -eq 'service,rank,test') "Compare: $did"; $CompareRoutes=$false
    $script:did=@(); $answer=''; Invoke-RankAndAct $false ''; Assert-True (($did -join ',') -eq 'rank') "Only looking: $did"
    $script:did=@(); $answer='1'; Invoke-RankAndAct $false ''; Assert-True (($did -join ',') -eq 'rank,service,connect') "Chosen in the terminal: $did"
    $script:did=@(); $SameCity=$true; Invoke-RankAndAct $false '1'; Assert-True ($did -notcontains 'service') "Same city: $did"
    # It keeps to servers Mullvad owns when this connection was made that way, and only then.
    function Get-Ranking { $script:own=$Filter.Owned; @{Best=@(@{Exit=@{ID='x1'}})} }
    $Filter=@{Owned=$false}
    foreach ($case in @('{"exit":"x1","owned":true}',$true),@('{"exit":"x1","hosts":"M247"}',$false),@('{"exit":"x2","owned":true}',$false)) {
        function Read-LocalText { $case[0] }
        Invoke-RankAndAct $false '1'
        Assert-True ($own -eq $case[1] -and !$Filter.Owned) "Same city after $($case[0]): $own"
    }
}
Assert-True ($body.ToString().Contains('Test-Cancel; Start-ObscuraService; Connect-ExitById $ExitId')) 'One chosen exit does not start the service'
$uses=@($body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Invoke-Monitor','Invoke-NewEntry','Invoke-ObscuraSetting','Invoke-KillSwitch','Invoke-DnsAction' -and $n.Extent.Text -match 'Start-ObscuraService'},$false))
Assert-True (!$uses.Count) "Starts a service nobody asked for: $($uses.Name)"

# ---- run.ps1 passes on only checked values
$run=[IO.File]::ReadAllText((Join-Path $folder 'run.ps1'))
Assert-True ($run.Contains("sameCity -is [bool]") -and $run.Contains("throw 'Invalid entry server.'") -and $run.Contains("'entry' { & `$tool -NewEntry @common }")) 'run.ps1 does not check the new fields'
Assert-True ($run.Contains("throw 'Invalid hosting companies.'")) 'run.ps1 does not check the hosting companies'
Assert-True ($run.Contains("'StrictCountries','OwnedOnly') {")) 'run.ps1 does not pass on which servers are allowed'
# ---- Connecting quickly: lists read ahead, waits that end at once, and fewer pings with the same pick
& {
    $ObscuraApi='https://lists.test'; $HaveCatalogCopy=$false; $Admin=$false
    . ([scriptblock]::Create(($body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Read-Json','Read-RecentJson'},$false) | ForEach-Object { $_.Extent.Text }) -join "`n"))
    function Start-Sleep {}
    function Invoke-WebRequest { $script:asked++; @{RawContentStream=[IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes('[{"id":"asked"}]'))} }
    $url="$ObscuraApi/relays"; $script:LiveLists=$null; $script:asked=0
    # A script block cannot run on another thread, so make finished and failed downloads by hand.
    $done=[Threading.Tasks.TaskCompletionSource[byte[]]]::new(); $done.SetResult([Text.Encoding]::UTF8.GetBytes('[{"id":"early"}]')); $script:Downloads=@{$url=$done.Task}
    Assert-True (@(Read-Json $url)[0].id -eq 'early' -and $asked -eq 0) 'A list that was read ahead is not used'
    Assert-True (@(Read-RecentJson $url)[0].id -eq 'early' -and $asked -eq 0) 'A list from this run is read again'
    Assert-True (@(Read-Json $url)[0].id -eq 'asked' -and $asked -eq 1) 'Read-Json no longer reads a new list'
    $script:LiveLists[$url].clock=@{Elapsed=[timespan]::FromSeconds(121)}
    $null=Read-RecentJson $url; Assert-True ($asked -eq 2) 'An old list counts as a new one'
    $bad=[Threading.Tasks.TaskCompletionSource[byte[]]]::new(); $bad.SetException([Exception]::new('down')); $script:Downloads=@{$url=$bad.Task}
    Assert-True (@(Read-Json $url)[0].id -eq 'asked' -and $asked -eq 3) 'A failed early download is not tried again'
    # A list read ahead that nobody used for a while, for example while the menu waited for an answer, is not a live one either.
    $script:DownloadClock=@{Elapsed=[timespan]::FromSeconds(121)}; $script:LiveLists=$null; $script:Downloads=@{$url=$done.Task}
    Assert-True (@(Read-RecentJson $url)[0].id -eq 'asked' -and $asked -eq 4) 'A list that was read ahead long ago counts as a new one'
    $script:DownloadClock=$null
    function Invoke-WebRequest { throw 'offline' }
    $script:LiveLists=$null; $null=Assert-Rejected { Read-RecentJson $url } 'a list nobody could read'
    Assert-True (!$script:LiveLists) 'A list that failed is kept'
}
& {
    . ([scriptblock]::Create(($body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Wait-ObscuraConnected','Wait-ObscuraDisconnected','Wait-ObscuraChange'},$false) | ForEach-Object { $_.Extent.Text }) -join "`n"))
    function Start-Sleep { param([int]$Milliseconds) $script:slept+=$Milliseconds }
    function Test-Cancel {}
    function Open-StatusWatch($Version) { $script:watched+=@($Version); $t=[Threading.Tasks.TaskCompletionSource[int]]::new(); $t.SetResult(4); @{pipe=[IO.MemoryStream]::new(); read=$t.Task} }
    function Get-ObscuraState { $s=$steps[[math]::Min($script:at,$steps.Count-1)]; $script:at++; @{State=$s[0];Exit=@{id=$s[1]};Version="v$($script:at)"} }
    function Reset-Wait($List) { $script:steps=$List; $script:at=0; $script:slept=0; $script:watched=@() }
    $Policy=New-RelayPolicy '' ''; $BothHops=''
    Reset-Wait @(@('connecting',''),@('connecting',''),@('connected','x1'))
    Assert-True ((Wait-ObscuraConnected 'x1').Exit.id -eq 'x1' -and ($watched -join ',') -eq 'v1,v2' -and $slept -le 100) "Waits longer than Obscura needs: $slept ms"
    # The connection from before must not count as the new one.
    Reset-Wait @(@('connected','old'),@('connecting',''),@('connected','new'))
    Assert-True ((Wait-ObscuraConnected $null).Exit.id -eq 'new' -and $slept -ge 500) 'Took the old connection for the new one'
    function Test-TunnelRoute { $script:left-- -gt 0 }
    $script:left=3; Reset-Wait @(,@('disconnected','')); Wait-ObscuraDisconnected; Assert-True ($slept -eq 550) "Stops waiting while the tunnel still has the route: $slept ms"
    $script:left=0; Reset-Wait @(,@('disconnected','')); Wait-ObscuraDisconnected; Assert-True ($slept -eq 400) 'No time for the routes of the tunnel to go'
    # Without that answer it looks every quarter of a second.
    function Open-StatusWatch { throw 'busy' }
    Reset-Wait @(@('connected','x1'),@('disconnected','')); Wait-ObscuraDisconnected; Assert-True ($slept -eq 650) "Fallback: $slept ms"
}
& {
    $Top=5; $MaxPerCity=2
    . ([scriptblock]::Create($body.Ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Select-PingTarget'},$false).Extent.Text))
    $entry=@(foreach ($i in 1..40) { [pscustomobject]@{ID="r$i";IP="r$i"} }); $all=@(foreach ($i in 1..500) { [pscustomobject]@{ID="x$i";Server="s$i";IP="e$i";Code='AA';City=$(if ($i -le 300) { 'Near' } else { "C$($i%25)" })} })
    $seen=@{}; foreach ($n in $entry) { $seen[$n.IP]=@(9,9) }; foreach ($i in 1..500) { $seen["e$i"]=@(($i+5),($i+3)) }
    $seen['e3']=@(); $seen['r7']=@(); $seen['e4']=@(,7)
    $kept=@(Select-PingTarget $entry $all $seen 1 @('x490','s480'))
    Assert-True (@($kept -like 'r*').Count -eq 39 -and $kept -notcontains 'e3' -and $kept -contains 'e4') 'Entry servers left out, or one kept that never answered'
    Assert-True (!(@(1..150 | Where-Object { $_ -ne 3 }) | Where-Object { "e$_" -notin $kept })) 'One of the nearest exits is gone'
    Assert-True ($kept -contains 'e490' -and $kept -contains 'e480') 'An exit with a history is gone'
    # One city with 300 servers must not push out all others.
    Assert-True (@($kept -like 'e3*' | Where-Object { $_ -in 'e301','e302','e310' }).Count -eq 3 -and $kept.Count -lt 300) "Other cities: $($kept.Count)"
    Assert-True (@(Select-PingTarget $entry $all $seen 2 @()) -notcontains 'e4') 'Kept one that can no longer get enough answers'
}
[Console]::WriteLine('Connection checks passed')
