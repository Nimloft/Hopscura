$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated/Hopscura.cmd'
$source=[IO.File]::ReadAllText($file)
$functions=[scriptblock]::Create($source).Ast.FindAll({
    param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]
},$false)
foreach ($fn in $functions) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-Rejected([scriptblock]$Operation) {
    try { & $Operation } catch { return }
    throw "Should have failed: $Operation"
}
$relays=@(
    @{id='ams';ip_v4='8.8.8.8';country_code='nl'}
    @{id='lon';ip_v4='1.1.1.1';country_code='gb'}
)
$policy=New-RelayPolicy 'NL' ''
if ((Get-RelayBlocks $policy $relays) -ne '1.1.1.1') { throw 'Allow list' }
if ((Get-RelayBlocks (New-RelayPolicy '' 'UK') $relays) -ne '1.1.1.1') { throw 'Block list' }
Assert-Rejected { New-RelayPolicy 'GB' 'UK' }
Assert-Rejected { New-RelayPolicy '1.1.1.1' '' }
Assert-Rejected { Get-RelayBlocks (New-RelayPolicy 'DE' '') $relays }
Assert-Rejected { Get-RelayBlocks $policy ($relays+@{ip_v4='127.0.0.1';country_code='gb'}) }
Assert-Rejected { Get-RelayBlocks $policy ($relays+@{ip_v4='8.8.8.8';country_code='gb'}) }
$state=@{Relay=$relays[0];Exit=@{id='exit1';country_code='ch'};Transport='quic';State='connected'}
if ((Get-RouteVerdict $state $policy 'exit1') -ne 'Match') { throw 'Route check' }
if ((Get-RouteVerdict $state $policy 'other') -ne 'Exit mismatch') { throw 'Exit drift' }
$state.Relay=$relays[1]
if ((Get-RouteVerdict $state $policy 'exit1') -ne 'Entry mismatch') { throw 'Relay drift' }
function Get-ObscuraState { $state }
function Set-ObscuraTunnel($selector,$active) { $script:disconnected=!$active }
Assert-Rejected { Wait-ObscuraConnected 'exit1' }
if (!$disconnected) { throw 'Disallowed relay accepted' }

# Exercise profile loading and ranking without network, registry or firewall writes.
function Get-ItemProperty { @{Travel='{"where":"Countries","countries":"CH","exclude":"US","relay":{"only":"NL","exclude":""},"privacy":true,"test":false}'} }
. Select-RouteProfile 'Travel'
if (!$PrivacyMode -or $Action -ne '1' -or $Policy.only -ne 'NL' -or !$IncludeSet.Contains('CH')) { throw 'Profile loading' }
Assert-Rejected { Select-RouteProfile 'Missing' }
function Read-Json($url) {
    if ($url -eq 'api/relays') { return $relays }
    if ($url -eq 'api/exits2') { return @{exits=@(@{id='exit1';country_code='ch';provider_id='demo';city_name='Zurich'})} }
    if ($url -eq 'hosts') { return @{wireguard=@{relays=@(@{hostname='demo';active=$true;ipv4_addr_in='9.9.9.9'})}} }
    throw 'Unexpected network request'
}
function Get-PhysicalAdapter { throw 'No physical probes allowed' }
function Get-IpCountry { throw 'No IP lookup allowed' }
function Test-Path { return $false }
function Write-Status($stage,$data) { if ($stage -eq 'ranked') { $script:rankedData=$data } }
$ObscuraApi='api'; $MullvadApi='hosts'; $Top=5; $Filter=@{}; $Origin=@{EnglishName='UK'}
$r=Get-Ranking $false
if ($r.Best.Count -ne 1 -or $null -ne $rankedData.ms -or $rankedData.server -ne 'demo') { throw 'Private shortlist' }
# Without history, a private shortlist starts with the exits nearest the home country, not the first by name.
& {
    function Read-Json($url) {
        if ($url -eq 'api/relays') { return $relays }
        if ($url -eq 'api/exits2') { return @{exits=@(foreach ($c in 'al-tia','ie-dub','au-syd') { $p=$c.Split('-'); @{id="x-$c";country_code=$p[0];city_code=$p[1];provider_id=$c;city_name=$c} })} }
        $where=[pscustomobject]@{'gb-lon'=[pscustomobject]@{latitude=51.5;longitude=-0.1};'gb-mnc'=[pscustomobject]@{latitude=53.5;longitude=-2.2};'al-tia'=[pscustomobject]@{latitude=41.3;longitude=19.8}
            'ie-dub'=[pscustomobject]@{latitude=53.3;longitude=-6.3};'au-syd'=[pscustomobject]@{latitude=-33.9;longitude=151.2}}
        return @{locations=$where;wireguard=@{relays=@(foreach ($c in 'al-tia','ie-dub','au-syd') { @{hostname=$c;active=$true;ipv4_addr_in='9.9.9.9'} })}}
    }
    $OriginCode='GB'; $IncludeSet=ConvertTo-CountrySet '' 'x'; $ExcludeSet=ConvertTo-CountrySet '' 'x'
    $near=@((Get-Ranking $false).Best | ForEach-Object { $_.Exit.Server }) -join ','
    if ($near -ne 'ie-dub,al-tia,au-syd') { throw "Private order: $near" }
}
$rows=@([pscustomobject]@{Total=$null;Exit=@{ID='unknown'}},[pscustomobject]@{Total=$null;Exit=@{ID='known'}})
$recent='{"known":{"count":5,"last":2000,"avg":21}}' | ConvertFrom-Json
if (@(Get-LearnedOrder $rows $recent 3000 | Sort-Object Score)[0].Exit.ID -ne 'known') { throw 'History order' }
'Route and Privacy Mode checks passed'

# Same policy must constrain both the ranked list and a cached picker selection.
function Read-Json($url) {
    if ($url -eq 'api/relays') { return $relays }
    if ($url -eq 'api/exits2') {
        return @{exits=@(
            @{id='gb-test';country_code='gb';provider_id='uk-demo';city_name='London'}
            @{id='nl-test';country_code='nl';provider_id='nl-demo';city_name='Amsterdam'}
        )}
    }
    if ($url -eq 'hosts') {
        return @{wireguard=@{relays=@(
            @{hostname='uk-demo';active=$true;ipv4_addr_in='9.9.9.9'}
            @{hostname='nl-demo';active=$true;ipv4_addr_in='8.8.4.4'}
        )}}
    }
    throw 'Unexpected request'
}
function Invoke-ConnectExit($row) { $script:picked=$row.Exit.ID }
$OriginCode='GB'; $BothHops='Abroad'; $AvoidCountries='US'; $ProfileName=''
. Use-BothHopPolicy
if ((Get-RelayBlocks $Policy $relays) -ne '1.1.1.1' -or !$ExcludeSet.Contains('US')) { throw 'Shared exclusions' }
$result=Get-Ranking $false
if ($result.Best.Count -ne 1 -or $result.Best[0].Exit.ID -ne 'nl-test') { throw 'Abroad ranking' }
Assert-Rejected { Connect-ExitById 'gb-test' }
Connect-ExitById 'nl-test'
if ($picked -ne 'nl-test') { throw 'Allowed exit rejected' }
$BothHops='Exclude'; $AvoidCountries='NL'
. Use-BothHopPolicy
if ((Get-RelayBlocks $Policy $relays) -ne '8.8.8.8') { throw 'Wrong first-hop exclusion' }
$result=Get-Ranking $false
if ($result.Best.Count -ne 1 -or $result.Best[0].Exit.ID -ne 'gb-test') { throw 'Home must be eligible' }
Assert-Rejected { Connect-ExitById 'nl-test' }
$AvoidCountries=''
Assert-Rejected { . Use-BothHopPolicy }
$BothHops='Abroad'; $OriginCode=''
Assert-Rejected { . Use-BothHopPolicy }
$OriginCode='GB'; $AvoidCountries='NL'
. Use-BothHopPolicy
Assert-Rejected { Get-Ranking $false }
function Get-ItemProperty { @{Away='{"where":"Abroad","countries":"","exclude":"US","relay":{"only":"","exclude":"US"},"privacy":true,"test":true}'} }
. Select-RouteProfile 'Away'
. Use-BothHopPolicy
if (!$ExcludeSet.Contains('GB') -or !$ExcludeSet.Contains('US') -or $Action -ne 'T') { throw 'Abroad profile' }
$state.Relay=$relays[0]; $state.Exit.country_code='gb'; $disconnected=$false
Assert-Rejected { Wait-ObscuraConnected 'exit1' }
if (!$disconnected) { throw 'Disallowed exit accepted' }
'Shared country selection passed'

# Pin direct switches before invoking the service, including when the base
# route would otherwise allow both countries.
$BothHops='';$ProfileName='';$Where=''
$IncludeSet=ConvertTo-CountrySet '' 'Exits'
$ExcludeSet=ConvertTo-CountrySet '' 'Never'
$InheritedCountry='NL';$picked=''
Assert-Rejected { Connect-ExitById 'gb-test' }
if ($picked) { throw 'Disallowed direct exit reached the service' }
Connect-ExitById 'nl-test'
if ($picked -ne 'nl-test') { throw 'Same-country switch blocked' }
$InheritedCountry='';$IncludeSet=ConvertTo-CountrySet 'GB' 'Picker'
Assert-Rejected { Connect-ExitById 'nl-test' }
'Strict direct selection checks passed'

# Shared exclusions apply to both hops. Separation adds an entry-only exclusion.
function Start-Sleep {}
$OriginCode='GB'
foreach ($BothHops in 'Abroad','Exclude') {
    $AvoidCountries=if ($BothHops -eq 'Abroad') { 'US' } else { 'GB,US' }
    . Use-BothHopPolicy
    $base=$Policy
    foreach ($strict in $true,$false) {
        foreach ($country in 'de','nl','fr') {
            $Policy=New-ConnectionPolicy $base $country $true $strict
            $state.Relay=@{id='bru';country_code='be'}
            $state.Exit.country_code=$country
            $disconnected=$false
            $null=Wait-ObscuraConnected 'exit1' 1
            if ($disconnected) { throw 'Valid separated route disconnected' }
            foreach ($bad in 'gb','us',$country) {
                $state.Relay.country_code=$bad
                $disconnected=$false
                Assert-Rejected { Wait-ObscuraConnected 'exit1' 1 }
                if (!$disconnected) { throw 'Invalid entry retained' }
            }
            $state.Relay.country_code='be'
            foreach ($bad in 'gb','us','') {
                $state.Exit.country_code=$bad
                $disconnected=$false
                Assert-Rejected { Wait-ObscuraConnected 'exit1' 1 }
                if (!$disconnected) { throw 'Invalid exit retained' }
            }
        }
    }
}
'Separated shared-route checks passed'

# Hosting companies to avoid: in the list, for one exit chosen directly, in a profile, and with a name that does not exist.
$constants=[scriptblock]::Create($source).Ast.FindAll({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -in '$HostNames','$EntryHosts'},$false)
foreach ($a in $constants) { . ([scriptblock]::Create($a.Extent.Text)) }
& {
    function Read-Json($url) {
        if ($url -eq 'api/relays') { return $relays }
        if ($url -eq 'api/exits2') { return @{exits=@(foreach ($n in 'a','b','c') { @{id="nl-$n";country_code='nl';city_code='ams';provider_id="nl-$n";city_name='Amsterdam'} })} }
        return @{wireguard=@{relays=@(@{hostname='nl-a';active=$true;ipv4_addr_in='9.9.9.9';provider='DataPacket'},@{hostname='nl-b';active=$true;ipv4_addr_in='8.8.4.4';provider='M247'},@{hostname='nl-c';active=$true;ipv4_addr_in='8.8.8.8'})}}
    }
    $OriginCode='GB'; $BothHops=''; $ProfileName=''; $Where=''; $InheritedCountry=''; $PrivacyMode=$true; $Filter=@{}
    $IncludeSet=ConvertTo-CountrySet '' 'x'; $ExcludeSet=ConvertTo-CountrySet '' 'x'
    function Get-Names { (@((Get-Ranking $false).Best | ForEach-Object { $_.Exit.ID }) | Sort-Object) -join ',' }
    $HostSet=ConvertTo-HostSet ''
    if ((Get-Names) -ne 'nl-a,nl-b,nl-c') { throw 'Nothing to avoid must change nothing' }
    foreach ($name in 'DataPacket','datapacket',' Datacamp ','CDN77') { $HostSet=ConvertTo-HostSet $name; if ((Get-Names) -ne 'nl-b') { throw "Avoiding '$name' gave $(Get-Names)" } }
    $script:picked=''; Assert-Rejected { Connect-ExitById 'nl-a' }; Assert-Rejected { Connect-ExitById 'nl-c' }
    Connect-ExitById 'nl-b'; if ($script:picked -ne 'nl-b') { throw 'An exit at another company was refused' }
    $HostSet=ConvertTo-HostSet 'M247,DataPacket'; Assert-Rejected { Get-Ranking $false }
    # A country with exits only at a company to avoid: say so, and name the company.
    $IncludeSet=ConvertTo-CountrySet 'NL' 'x'; $why=try { $null=Get-Ranking $false; '' } catch { $_.Exception.Message }
    if ($why -notmatch 'Netherlands.*avoid.*DataPacket') { throw "Unclear message: $why" }
    $IncludeSet=ConvertTo-CountrySet '' 'x'
    $HostSet=ConvertTo-HostSet 'DataPaket'; Assert-Rejected { Get-Ranking $false }; Assert-Rejected { Connect-ExitById 'nl-b' }
    $HostSet=ConvertTo-HostSet 'Creanova'; if ((Get-Names) -ne 'nl-a,nl-b') { throw 'A company without exits here must be fine' }
    $HostSet=ConvertTo-HostSet ''; $Filter=@{Provider='m247,datacamp'}; if ((Get-Names) -ne 'nl-a,nl-b') { throw 'Only these companies' }
    foreach ($bad in "a'b",'-x','a;$(x)',('a'*41),"M247`nx") { Assert-Rejected { ConvertTo-HostSet $bad } }
    function Get-ItemProperty { @{Apart='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false,"hosts":"DataPacket,xtom"}';Plain='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false}'} }
    . Select-RouteProfile 'Apart'; if ($HostSet.Count -ne 2 -or !$HostSet.Contains('datapacket')) { throw 'The profile lost its hosting companies' }
    . Select-RouteProfile 'Plain'; if ($HostSet.Count) { throw 'Another profile kept them' }
}
# Only servers Mullvad owns: in the list, for one exit chosen directly, together with companies to avoid, and in a profile.
& {
    function Read-Json($url) {
        if ($url -eq 'api/relays') { return $relays }
        if ($url -eq 'api/exits2') { return @{exits=@(foreach ($n in 'a','b','c','d') { @{id="nl-$n";country_code='nl';city_code='ams';provider_id="nl-$n";city_name='Amsterdam'} })} }
        $list=@{wireguard=@{relays=@(@{hostname='nl-a';active=$true;ipv4_addr_in='9.9.9.9';provider='Blix';owned=$true},@{hostname='nl-b';active=$true;ipv4_addr_in='8.8.4.4';provider='M247';owned=$false}
            @{hostname='nl-c';active=$true;ipv4_addr_in='8.8.8.8';provider='M247'},@{hostname='nl-d';active=$true;ipv4_addr_in='1.1.1.1';provider='31173';owned=$true})}}
        return $list
    }
    $OriginCode='GB'; $BothHops=''; $ProfileName=''; $Where=''; $InheritedCountry=''; $PrivacyMode=$true; $Filter=@{Owned=$true}
    $IncludeSet=ConvertTo-CountrySet '' 'x'; $ExcludeSet=ConvertTo-CountrySet '' 'x'; $HostSet=ConvertTo-HostSet ''
    function Get-Names { (@((Get-Ranking $false).Best | ForEach-Object { $_.Exit.ID }) | Sort-Object) -join ',' }
    if ((Get-Names) -ne 'nl-a,nl-d') { throw "Owned gave $(Get-Names)" }
    $script:picked=''; Assert-Rejected { Connect-ExitById 'nl-b' }; Assert-Rejected { Connect-ExitById 'nl-c' }
    if ($script:picked) { throw 'A rented exit reached the service' }
    Connect-ExitById 'nl-a'; if ($script:picked -ne 'nl-a') { throw 'An owned exit was refused' }
    $HostSet=ConvertTo-HostSet 'Blix'; if ((Get-Names) -ne 'nl-d') { throw 'Owned, and not at a company to avoid' }
    Assert-Rejected { Connect-ExitById 'nl-a' }
    $HostSet=ConvertTo-HostSet 'Blix,31173'; $why=try { $null=Get-Ranking $false; '' } catch { $_.Exception.Message }
    if ($why -notmatch 'only servers Mullvad owns.*avoid.*Blix') { throw "Unclear message: $why" }
    $IncludeSet=ConvertTo-CountrySet 'NL' 'x'; $why=try { $null=Get-Ranking $false; '' } catch { $_.Exception.Message }; $IncludeSet=ConvertTo-CountrySet '' 'x'
    if ($why -notmatch 'Netherlands that match\. You allow only servers Mullvad owns\.') { throw "Unclear message: $why" }
    $HostSet=ConvertTo-HostSet ''; $Filter=@{Owned=$false}
    # Strict mode is the reason when it leaves out the country that was asked for, and is not named without it.
    function Get-Why([bool]$Local) { try { $null=Get-Ranking $Local; '' } catch { $_.Exception.Message } }
    $InheritedCountry='DE'; $IncludeSet=ConvertTo-CountrySet 'NL' 'x'; $why=Get-Why $false
    if ($why -cne 'Strict mode keeps your exit in Germany, and no exit there fits this choice. To change country, connect with a profile or My settings.') { throw "Unclear message: $why" }
    $IncludeSet=ConvertTo-CountrySet '' 'x'; $OriginCode='NL'; if ((Get-Why $true) -notmatch '^Strict mode keeps') { throw 'Strict mode at home is not named' }
    $OriginCode='GB'; $InheritedCountry='NL'; $HostSet=ConvertTo-HostSet 'M247,Blix,31173'; $why=Get-Why $false
    if ($why -notmatch '^Strict mode keeps your exit in the Netherlands|^Strict mode keeps your exit in Netherlands' -or $why -notmatch 'avoid.*M247') { throw "Unclear message: $why" }
    $InheritedCountry=''; $why=Get-Why $false; if (!$why -or $why -match 'Strict') { throw "Strict mode was blamed: $why" }
    $HostSet=ConvertTo-HostSet ''
    function Get-ItemProperty { @{Own='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false,"owned":true}';Any='{"where":"Abroad","countries":"","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false}'} }
    $before=$Filter
    & { . Select-RouteProfile 'Own'; if (!$Filter.Owned) { throw 'The profile lost its choice' } }
    if ($before.Owned) { throw 'The choice outlived the profile' }
    . Select-RouteProfile 'Any'; if ($Filter.Owned) { throw 'Another profile kept it' }
}
# Maximum privacy, from the saved profile to the rules of the connection: only exits that fit, and an entry server in another allowed country.
& {
    $made=@{Max=(ConvertTo-Json (New-PrivateProfile 'PL') -Compress)}
    function Get-ItemProperty { $made }
    function Read-Json($url) {
        if ($url -eq 'api/relays') { return @(@{id='ZRH-001';country_code='ch';city_code='zrh';city_name='Zurich';ip_v4='1.1.1.1'},@{id='PRG-001';country_code='cz';city_code='prg';city_name='Prague';ip_v4='8.8.8.8'},@{id='AMS-001';country_code='nl';city_code='ams';city_name='Amsterdam';ip_v4='9.9.9.9'}) }
        if ($url -eq 'api/exits2') { return @{exits=@(foreach ($n in 'ch-good','ch-rent','fi-good','fi-same','pl-home','se-eyes') { @{id=$n;country_code=$n.Substring(0,2);city_code='x';provider_id=$n;city_name=$n} })} }
        $row={ param($Name,$Owned,$Company) @{hostname=$Name;active=$true;ipv4_addr_in='8.8.4.4';provider=$Company;owned=$Owned} }
        return @{wireguard=@{relays=@((& $row 'ch-good' $true '31173'),(& $row 'ch-rent' $false 'M247'),(& $row 'fi-good' $true 'Blix'),(& $row 'fi-same' $true 'DataPacket'),(& $row 'pl-home' $true 'xtom'),(& $row 'se-eyes' $true '31173'))}}
    }
    $OriginCode='PL'; $InheritedCountry=''; $Filter=@{Owned=$false}
    . Select-RouteProfile 'Max'
    if (!$StrictCountries -or !$SeparateCountries -or !$PrivacyMode -or $BothHops -or $Action -ne '1' -or $ProfileDns.provider -ne 'obscura') { throw 'Maximum privacy lost an option' }
    $got=(@((Get-Ranking $false).Best | ForEach-Object { $_.Exit.ID }) | Sort-Object) -join ','
    if ($got -ne 'ch-good,fi-good') { throw "Maximum privacy chose from $got" }
    foreach ($case in @('ch','PRG-001'),@('fi','ZRH-001,PRG-001')) {
        $rules=New-ConnectionPolicy (Get-BasePolicy $Policy) $case[0] $SeparateCountries $StrictCountries
        $in=(@(Read-Json 'api/relays') | Where-Object { Test-Relay $rules $_ } | ForEach-Object { $_.id }) -join ','
        if ($in -ne $case[1] -or !$rules.strict -or !$rules.split) { throw "With an exit in $($case[0]) it can enter at $in" }
    }
}
'Maximum privacy checks passed'
# Which company runs an entry server. Unknown stays unknown.
foreach ($case in @('138.199.24.0','DataPacket'),@('138.199.25.255','DataPacket'),@('138.199.26.0',''),@('138.199.23.255',''),@('89.187.187.255','DataPacket'),@('212.50.235.1','IT7 Networks'),@('8.8.8.8',''),@('nonsense',''),@('','')) {
    if ((Get-EntryHost $case[0]) -cne $case[1]) { throw "Company of $($case[0]): $(Get-EntryHost $case[0])" }
}
$CatalogDir=Join-Path ([IO.Path]::GetTempPath()) "hopscura-test-$PID"; $null=[IO.Directory]::CreateDirectory($CatalogDir)
try {
    [IO.File]::WriteAllText("$CatalogDir\relays.json",'[{"id":"AMS-001","ip_v4":"138.199.24.7"},{"id":"AMS-002","ip_v4":"8.8.8.8"}]')
    [IO.File]::WriteAllText("$CatalogDir\mullvad.json",'{"wireguard":{"relays":[{"hostname":"nl-a","location":"x"},{"hostname":"nl-ab","active":true,"provider":"DataPacket"},{"hostname":"nl-own","active":true,"owned":true,"provider":"Blix","stboot":true,"ipv4_addr_in":"9.9.9.9"},{"hostname":"nl-rent","active":true,"owned":false,"provider":"M247","stboot":false,"features":{"daita":{}}}]}}')
    $h=Get-HopHosts 'AMS-001' 'nl-ab'; if ($h.entry -ne 'DataPacket' -or $h.exit -ne 'DataPacket') { throw 'Both companies' }
    $h=Get-HopHosts 'AMS-002' 'nl-a'; if ($h.entry -or $h.exit) { throw "A company was guessed: $($h.entry) $($h.exit)" }
    if ($null -ne $h.owned -or $null -ne $h.ram) { throw 'An owner was guessed' }
    $h=Get-HopHosts 'AMS-002' 'nl-own'; if ($h.exit -ne 'Blix' -or $h.owned -ne $true -or $h.ram -ne $true) { throw 'An owned server' }
    $h=Get-HopHosts 'AMS-002' 'nl-rent'; if ($h.exit -ne 'M247' -or $h.owned -isnot [bool] -or $h.owned -or $h.ram -isnot [bool] -or $h.ram) { throw 'A rented server' }
} finally { [IO.Directory]::Delete($CatalogDir,$true) }
# The app and the key settings offer the same companies.
$root=Split-Path $PSScriptRoot
foreach ($pair in @('gui\Hosts.cs','HostNames=\{(.*?)\}'),@('com.nimloft.obscura.sdPlugin\ui\pi.html','HOSTS = \[(.*?)\]')) {
    $list=[regex]::Match([IO.File]::ReadAllText("$root\$($pair[0])"),$pair[1]).Groups[1].Value -replace '["'' ]',''
    if ($list -cne ($HostNames -join ',')) { throw "$($pair[0]) lists other hosting companies" }
}
# A profile saved in the terminal, and what a connection remembers for the next move.
& {
    $answers=[Collections.Queue]::new(@('Test','International','','','','','Datacamp,xtom','Y','N','N','N','N','N'))
    function Read-Choice { $answers.Dequeue() }; function Get-ItemProperty {}; function Test-Path { $true }; function Get-DnsInfo { @{name='x'} }; function Write-Host {}
    function Set-ItemProperty { param($LiteralPath,$Name,$Value) $script:saved=$Value }; $ProfileKey='p'
    Save-RouteProfile; if (($saved | ConvertFrom-Json).hosts -cne 'DataPacket,xtom') { throw "The terminal saved: $saved" }
    if (($saved | ConvertFrom-Json).owned -ne $true) { throw "The terminal lost which servers are allowed: $saved" }
    function Sync-LanRoutes {}; function Close-OutsideConnection {}; function Use-KillSwitch { '' }; function Save-LocalValue($Name,$Value) { $script:saved=$Value }
    $ProfileName=''
    $HostSet=ConvertTo-HostSet 'M247'; $null=Complete-Connection 'e1'; if (($saved | ConvertFrom-Json).hosts -cne 'M247') { throw "Remembered: $saved" }
    $HostSet=ConvertTo-HostSet ''; $null=Complete-Connection 'e1'; if (($saved | ConvertFrom-Json).hosts -cne '') { throw "Remembered: $saved" }
    foreach ($own in $true,$false) { $Filter=@{Owned=$own}; $null=Complete-Connection 'e1'; if (($saved | ConvertFrom-Json).owned -ne $own) { throw "Remembered: $saved" } }
}
'Hosting company checks passed'
