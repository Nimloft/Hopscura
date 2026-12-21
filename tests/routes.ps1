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
if ((Get-RouteVerdict $state $policy 'exit1') -ne 'Relay mismatch') { throw 'Relay drift' }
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
