# Checks the list of companies behind entry servers ($EntryHosts in engine/05-lists-and-places.ps1) against the servers Obscura
# has now. Changes nothing. For a server that is not in it, says which network announces its address, from RIPEstat.
#   -All  looks up every entry server, to find ones that moved to another company
param([switch]$All)
$ErrorActionPreference='Stop'
[Net.ServicePointManager]::SecurityProtocol=[Net.ServicePointManager]::SecurityProtocol -bor 3072
$ast=[scriptblock]::Create([IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'engine/05-lists-and-places.ps1'))).Ast
foreach ($name in 'Test-PublicAddress','Get-EntryHost') { . ([scriptblock]::Create($ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name},$true).Extent.Text)) }
. ([scriptblock]::Create($ast.Find({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq '$EntryHosts'},$true).Extent.Text))
function Read-Page([string]$Url) { (Invoke-WebRequest $Url -UseBasicParsing -TimeoutSec 20).Content | ConvertFrom-Json }
$servers=@(Read-Page 'https://v1.api.prod.obscura.net/api/relays' | ForEach-Object { $_ })
if (!$servers.Count) { throw 'The server list is empty.' }
$unknown=@($servers | Where-Object { !(Get-EntryHost ([string]$_.ip_v4)) })
foreach ($s in $(if ($All) { $servers } else { $unknown })) {
    $who=try {
        $found=Read-Page "https://stat.ripe.net/data/prefix-overview/data.json?resource=$($s.ip_v4)"
        "$($found.data.resource)  $(@($found.data.asns | ForEach-Object { $_.holder }) -join ', ')"
    } catch { 'no answer from RIPEstat' }
    $listed=Get-EntryHost ([string]$s.ip_v4)
    "$($s.id)  $($s.ip_v4)  $(if ($listed) { $listed } else { 'not in the list' })  |  $who"
}
if ($unknown.Count) { Write-Warning "$($unknown.Count) of $($servers.Count) entry servers have no known company. Add their networks to `$EntryHosts in engine/05-lists-and-places.ps1, then run tools/engine.ps1." }
else { "The company of all $($servers.Count) entry servers is known." }
