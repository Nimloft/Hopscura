# Tests for the Linux version that need no Linux: it can be made, and its own functions keep to what the shared ones expect.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$temp=Join-Path ([IO.Path]::GetTempPath()) "hopscura-linux-$PID"
function Assert-Equal($Expected,$Actual,[string]$What) { if ("$Expected" -cne "$Actual") { throw "${What}: expected '$Expected', got '$Actual'" } }
try {
    & (Join-Path $root 'tools/linux.ps1') -Out $temp
    $text=[IO.File]::ReadAllText((Join-Path $temp 'hopscura.ps1'))
    foreach ($name in 'hopscura.ps1','entry-rules','dns-rules','install.sh') {
        $made=[IO.File]::ReadAllText((Join-Path $temp $name))
        if ($made.Contains("`r") -or !$made.StartsWith('#!')) { throw "$name needs Linux line endings and a first line that says what runs it" }
    }
    $ast=[Management.Automation.Language.Parser]::ParseInput($text,[ref]$null,[ref]$null)
    foreach ($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Parent -isnot [Management.Automation.Language.FunctionMemberAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
    # .NET Framework cannot rename over a file.
    function Write-WholeFile([string]$Path,[string]$Text) { [IO.File]::WriteAllText($Path,$Text) }

    $SettingsKey=Join-Path $temp 'config'; $ProfileKey=Join-Path $SettingsKey 'profiles'; $StateKey=Join-Path $temp 'state'
    foreach ($dir in $ProfileKey,$StateKey) { $null=[IO.Directory]::CreateDirectory($dir) }
    Assert-Equal '' (Read-LocalText 'KeyChange') 'a value that is not there'
    Save-LocalValue 'KeyChange' 'daily'
    Assert-Equal 'daily' (Read-LocalText 'keychange') 'a saved value, whatever its capitals'
    Save-LocalValue 'SlowPercent' '70'
    Assert-Equal 70 (Read-SlowLimits).percent 'all values of a key at once'
    $refused=$false; try { Save-LocalValue '../evil' 'x' } catch { $refused=$true }; Assert-Equal $true $refused 'a name that leaves the folder'

    # All the names in one call, as the DNS menu does.
    foreach ($id in 'NextDnsProfile','NextDnsDevice','ControlDResolver','ControlDDevice') { Save-LocalValue $id 'abc123' }
    Remove-ItemProperty -LiteralPath $SettingsKey -Name NextDnsProfile,NextDnsDevice,ControlDResolver,ControlDDevice -ErrorAction SilentlyContinue
    foreach ($id in 'NextDnsProfile','NextDnsDevice','ControlDResolver','ControlDDevice') { Assert-Equal '' (Read-LocalText $id) "$id after forgetting it" }
    Assert-Equal 'daily' (Read-LocalText 'KeyChange') 'other values stay'
    # Without systemd-resolved: nothing is known, and nothing fails.
    & {
        $NrptKey=$temp; $DnsRelayAddress='127.0.0.55'
        function Get-Command { param($Name,$CommandType,$ErrorAction) }
        function resolvectl { throw 'resolvectl was started' }
        Assert-Equal '' (Get-NrptServers) 'the servers in use'
        Assert-Equal 0 @(Get-DnsClientNrptPolicy -ErrorAction SilentlyContinue | ForEach-Object { $_.NameServers } | Where-Object { $_ }).Count 'the leak check goes on'
    }
    # Obscura leaves its adapter in place after disconnecting, without DNS servers. That is not connected.
    & {
        $NrptKey=$temp; function Test-Resolved { $true }; function resolvectl { $shown }
        $shown='Link 3 (obscuravpn):'; Assert-Equal $false (Test-ObscuraDns) 'disconnected, with the adapter still there'
        $shown='Link 3 (obscuravpn): 10.64.0.1'; Assert-Equal $true (Test-ObscuraDns) 'connected'
        function Assert-DnsAllowed {}; function Get-DnsLines {}; function Invoke-DnsTool { $true }; function Reset-Dns { $script:undone=$true }; function Start-Sleep { throw 'waited for a service that only starts work once connected' }
        $shown='Link 3 (obscuravpn):'; $script:undone=$false; Set-Dns @{provider='quad9';name='Quad9';relay='';tls='x';servers=@('9.9.9.9')} 6>$null
        Assert-Equal $false $script:undone 'a provider chosen while disconnected is kept'
    }
    # Obscura's kill switch ends with a disconnect, so another entry server is reached through another exit, never through a disconnect.
    & {
        $ObscuraApi='api'; $CancelFile=''; $StrictCountries=$false; $SeparateCountries=$false; $BothHops=''; $Filter=@{}
        $script:vpn=[pscustomobject]@{State='connected';Exit=@{id='a1';country_code='de';city_code='fra';provider_id='a1';city_name='x'};Relay=@{id='AMS-001';city_name='x';country_code='nl'};TunnelArgs=@{exit=@{exit=@{id='a1'}}};LastExit=$null}
        $script:went=@()
        function Get-ObscuraState { $script:vpn }
        function Read-Catalog { [pscustomobject]@{exits=@(@{id='a1';country_code='de';city_code='fra'},@{id='x1';country_code='fr';city_code='par'},@{id='b1';country_code='de';city_code='ber'},@{id='a2';country_code='de';city_code='fra'}) | ForEach-Object { [pscustomobject]$_ }} }
        function Set-ObscuraTunnel($Selector,[bool]$Active,[switch]$RankedExit) { $script:went+=$(if ($Active) { $Selector.exit.id } else { 'down' }) }
        function Wait-ObscuraConnected { $script:vpn }; function Wait-ObscuraDisconnected {}; function Initialize-RelayFilter {}; function Initialize-NextStep {}; function Set-RelayPolicy {}; function Write-Status {}; function Write-Host {}
        function Test-Cancel {}; function Complete-Connection {}; function Format-ObscuraState {}; function Read-RoutePolicy { @{only='';exclude=''} }; function Close-OutsideConnection {}
        function Read-Json { @([pscustomobject]@{id='AMS-001';country_code='nl';ip_v4='8.8.8.8'},[pscustomobject]@{id='LON-001';country_code='gb';ip_v4='1.1.1.1'}) }
        Invoke-NewEntry; Assert-Equal 'a2,a1' ($script:went -join ',') 'a new entry server'
        $script:went=@(); $null=Invoke-ObscuraReconnect; Assert-Equal 'a2,a1' ($script:went -join ',') 'reconnecting'
        $Policy=@{only='';exclude='';relay='LON-001'}
        $script:went=@(); $null=Connect-ObscuraExit 'a1' 'DE'; Assert-Equal 'a2,a1' ($script:went -join ',') 'the same exit with other rules'
        $script:went=@(); $null=Connect-ObscuraExit 'x1' 'FR'; Assert-Equal 'x1' ($script:went -join ',') 'another exit'
        function Read-Catalog { throw 'offline' }
        $script:went=@(); $null=Invoke-ObscuraReconnect 3>$null; Assert-Equal 'down,a1' ($script:went -join ',') 'no other exit known'
    }
    # The home country, also from an older name of a time zone.
    $OldZones=[regex]::Match($text,'(?m)^\$OldZones = ''([^'']+)''').Groups[1].Value
    $same=[regex]::Match([IO.File]::ReadAllText((Join-Path $root 'linux/app/Adapter.cs')),'const string OldZones="([^"]+)"').Groups[1].Value
    if (!$OldZones -or $OldZones -cne $same) { throw 'The app and the terminal version have different time zone names' }
    $tab=Join-Path $temp 'zone.tab'; [IO.File]::WriteAllText($tab,"# comment`nIN`t+2232+08822`tAsia/Kolkata`nNL`t+5222+00454`tEurope/Amsterdam`n")
    foreach ($z in @('Asia/Kolkata','IN'),@('Europe/Amsterdam','NL'),@('Asia/Calcutta','IN'),@('Europe/Kiev','UA'),@('Iceland','IS'),@('US/Eastern','US'),@('GB','GB'),@('UTC',''),@('Etc/UTC',''),@('IN','')) { Assert-Equal $z[1] (Get-ZoneCountry $z[0] $tab) "the country of $($z[0])" }
    [IO.File]::Delete($tab)
    # A country guessed from the language must not decide which one to keep both servers out of.
    & {
        $BothHops='Abroad'; $OriginCode='US'; $HomeGuessed=$true
        $why=''; try { . Use-BothHopPolicy 6>$null } catch { $why=$_.Exception.Message }
        Assert-Equal $true $why.StartsWith('Your time zone') 'both hops outside a guessed country'
        $HomeGuessed=$false; . Use-BothHopPolicy 6>$null; Assert-Equal 'US' $Policy.exclude 'both hops outside a known country'
    }
    # Nor what "Private" leaves out, in the terminal and in the app.
    & {
        $OriginCode='PL'; $HomeGuessed=$true
        function Read-Choice($Text) { if ($Text -like 'Profile name*') { 'Max' } else { 'Private' } }
        $why=''; try { Save-RouteProfile 6>$null } catch { $why=$_.Exception.Message }
        Assert-Equal $true $why.StartsWith('Your time zone') 'maximum privacy with a guessed country'
        Assert-Equal $false ([bool](Get-ItemProperty -LiteralPath $ProfileKey -Name 'Max' -ErrorAction SilentlyContinue)) 'nothing is saved then'
        $HomeGuessed=$false; Save-RouteProfile 6>$null; $made=(Get-ItemProperty -LiteralPath $ProfileKey -Name 'Max').Max | ConvertFrom-Json
        Assert-Equal 'CH,EE,FI' $made.countries 'maximum privacy with a known country'
        Remove-ItemProperty -LiteralPath $ProfileKey -Name 'Max'
    }
    & (Join-Path $root 'tools/linux-app.ps1') -Out (Join-Path $temp 'app') | Out-Null
    Assert-Equal $true ([IO.File]::ReadAllText((Join-Path $temp 'app/gui-Private.cs')).Contains('void NewPrivate(){Microsoft.Win32.Home.Forget();if(HomeCode()=="")throw ')) 'the app checks the time zone first'

    function Get-CountryRegion($Name) { [Globalization.RegionInfo]::new($Name) }
    function Resolve-ProfileName($Name) { $Name }
    Set-ItemProperty -LiteralPath $ProfileKey -Name 'Travel' -Value '{"where":"Countries","countries":"DE,NL","exclude":"","relay":{"only":"BE","exclude":"","id":""},"privacy":true,"test":false,"separate":true,"strict":false,"hosts":"DataPacket"}'
    . Select-RouteProfile 'travel'
    Assert-Equal 'BE' $Policy.only 'the entry country of a profile'
    Assert-Equal 'DataPacket' (@($HostSet) -join ',') 'the companies a profile avoids'

    # The rules: what is sent to the part that runs as root, and no password when there is nothing to do.
    $script:sent=@(); $script:saved=@()
    function Get-SavedBlocks { $script:saved }
    function sudo { $script:sent+=,(@($args | Select-Object -Skip 1)+@($input)); $global:LASTEXITCODE=0 }
    $RulesTool='entry-rules'; $script:RulesBefore=$null
    $list=@(@{id='BRU-001';country_code='be';ip_v4='193.32.126.240'},@{id='LON-001';country_code='gb';ip_v4='8.8.8.8'}) | ForEach-Object { [pscustomobject]$_ }
    Set-RelayPolicy @{only='';exclude=''} $list 6>$null
    Assert-Equal 0 $script:sent.Count 'no rules before or after'
    Set-RelayPolicy @{only='BE';exclude=''} $list 6>$null
    Assert-Equal 'set 8.8.8.8' ($script:sent[0] -join ' ') 'the servers to block'
    Assert-Equal 'BE' (Read-RoutePolicy).only 'the saved rules'
    $script:saved=@('8.8.8.8')
    Set-RelayPolicy @{only='';exclude=''} $list 6>$null
    Assert-Equal 'clear' ($script:sent[1] -join ' ') 'clearing them'
    function sudo { $global:LASTEXITCODE=1 }
    $failed=$false; try { Set-RelayPolicy @{only='GB';exclude=''} $list 6>$null } catch { $failed=$true }
    Assert-Equal $true $failed 'a refused password is an error'
    Assert-Equal '' (Read-RoutePolicy).only 'rules that were refused are not saved'
    # DNS: the part that runs as root takes only lines it knows, so everything we send has to be one of those.
    $root1=[IO.File]::ReadAllText((Join-Path $temp 'dns-rules'))
    $lineRule=[regex]::Match($root1,'grep -Evq "(\^\(provider=.*\)\\\$)" "\$1"').Groups[1].Value
    if (!$lineRule) { throw 'dns-rules no longer checks its lines' }
    $lineRule=$lineRule.Replace('($url)','(https://$host(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]{0,200})').Replace('=$url','=https://$host(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]{0,200}').Replace('$host','[A-Za-z0-9.-]{1,253}').Replace('$ip','[0-9A-Fa-f.:]{2,45}').Replace('\$','$')
    foreach ($v in 'DnsPresets','DnsRelayAddress','ObliviousKey') { $a=$ast.Find({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq "`$$v"},$false); if ($a) { . ([scriptblock]::Create($a.Extent.Text)) } }
    function Get-ObliviousKey { 'A'*43+'=' }
    foreach ($choice in @{provider='cloudflare'},@{provider='quad9'},@{provider='controld-p2'},@{provider='nextdns-free'},@{provider='nextdns';id='abc123';device='My PC'},@{provider='controld';id='abcd1234';device='laptop'},@{provider='spread';providers='cloudflare,quad9,dnssb'}) {
        $lines=@(Get-DnsLines (Resolve-DnsChoice $choice))
        foreach ($line in $lines) { if ($line -cnotmatch $lineRule) { throw "$($choice.provider): dns-rules would refuse '$line'" } }
        Assert-Equal 1 @($lines -like 'mode=*').Count "$($choice.provider) goes through the relay, which checks the certificate"
        Assert-Equal $true (@($lines -like 'up=*').Count -ge 1) "$($choice.provider) has a server"
    }
    foreach ($bad in 'servers=1.1.1.1#evil','name=$(id)','up=a|1.1.1.1|x;y|','provider=a b','other=1') { if ($bad -cmatch $lineRule) { throw "dns-rules would take '$bad'" } }
    Assert-Equal 'https://dns.quad9.net/dns-query' (Test-CustomDns '9.9.9.9' 'dns.quad9.net').template 'a DNS over TLS name'
    Assert-Equal '' (Test-CustomDns '9.9.9.9' '').template 'no encryption'
    foreach ($bad in @('127.0.0.1',''),@('192.168.1.1',''),@('1.1.1',''),@('9.9.9.9','dns quad9')) { $refused=$false; try { $null=Test-CustomDns $bad[0] $bad[1] } catch { $refused=$true }; Assert-Equal $true $refused "custom DNS '$($bad -join ' ')'" }
    # PowerShell 7 says a page is missing in other words than Windows PowerShell.
    function Read-Json { throw 'Cannot read https://am.i.mullvad.net/dnsleak/x - Response status code does not indicate success: 404 (Not Found).' }
    Assert-Equal 0 @(Read-DnsTest 'x').Count 'no lookup seen by the test site'
    function Read-Json { throw 'Cannot read https://am.i.mullvad.net/dnsleak/x - Response status code does not indicate success: 500 (Error).' }
    $failed=$false; try { $null=Read-DnsTest 'x' } catch { $failed=$true }; Assert-Equal $true $failed 'a test site that fails'
    # The installer copies every file that is made, and removes what it installs.
    $install=[IO.File]::ReadAllText((Join-Path $temp 'install.sh'))
    foreach ($f in Get-ChildItem -LiteralPath $temp -File) { if ($f.Name -ne 'install.sh' -and !$install.Contains($f.Name)) { throw "install.sh does not install $($f.Name)" } }
    # Nobody has to install PowerShell: everything starts the one inside hopscura-engine, made for the same .NET as the app.
    foreach ($f in Get-ChildItem -LiteralPath $temp -File) { if ([IO.File]::ReadAllText($f.FullName) -match '\bpwsh\b') { throw "$($f.Name) still starts a separate PowerShell" } }
    foreach ($name in 'hopscura.ps1','install.sh','hopscura-dns-relay.service') { Assert-Equal $true ([IO.File]::ReadAllText((Join-Path $temp $name)).Contains('desktop/hopscura-engine')) "$name uses the engine" }
    Assert-Equal $true ([IO.File]::ReadAllText((Join-Path $root 'linux/app/Linux.cs')).Contains('/usr/lib/hopscura/desktop/hopscura-engine ')) 'the app uses the engine'
    foreach ($part in 'Version','TargetFramework') {
        $both=foreach ($f in 'linux/app/Hopscura.csproj','linux/engine/Engine.csproj') { [regex]::Match([IO.File]::ReadAllText((Join-Path $root $f)),"<$part>(.*?)</$part>").Groups[1].Value }
        if (!$both[0] -or $both[0] -ne $both[1]) { throw "The app and the engine have a different $part" }
    }
    Assert-Equal $true (Test-Path -LiteralPath (Join-Path $temp 'engine/dns-relay.cs')) 'the DNS relay is built into the engine'
    # The desktop app: every replacement in the pages still fits, and nothing of Windows is left in what they name.
    $app=Join-Path $temp 'app'
    & (Join-Path $PSScriptRoot '..\tools\linux-app.ps1') -Out $app | Out-Null
    foreach ($name in 'App.axaml','MainWindow.axaml','Linux.cs','Adapter.cs','brand.png','gui-Overview.cs') { Assert-Equal $true (Test-Path -LiteralPath (Join-Path $app $name)) "$name of the app" }
    foreach ($page in Get-ChildItem -LiteralPath $app -Filter 'gui-*.cs') {
        foreach ($word in 'DllImport','schtasks','System.Drawing') { if ([IO.File]::ReadAllText($page.FullName).Contains($word)) { throw "$($page.Name) still has $word" } }
    }
    'Linux checks passed'
} finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force } }
