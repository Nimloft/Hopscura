# The files the helper shares with the app and the plugin, in a temporary folder and with a made-up registry.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot '../com.nimloft.obscura.sdPlugin/elevated'
$body=[scriptblock]::Create([IO.File]::ReadAllText((Join-Path $folder 'Hopscura.cmd')))
foreach ($fn in $body.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) { . ([scriptblock]::Create($fn.Extent.Text)) }
function Assert-True($value,$why) { if (!$value) { throw $why } }
$temp=Join-Path ([IO.Path]::GetTempPath()) "HopscuraTest$([guid]::NewGuid().ToString('N'))"
$null=New-Item -ItemType Directory $temp
$keepLocal=$env:LOCALAPPDATA
try {
    # ---- A reader never finds half a file
    Add-Type 'using System;using System.IO;using System.Threading;public static class Reader{public static volatile bool Stop;public static int Good,Bad;
        public static Thread Go(string path){var t=new Thread(()=>{while(!Stop){string s;
            try{using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var r=new StreamReader(f))s=r.ReadToEnd();}catch(UnauthorizedAccessException){continue;}catch(IOException){continue;}
            if(s.EndsWith("end"))Good++;else Bad++;}});t.Start();return t;}}'
    $StatusFile=Join-Path $temp 'status.json'
    Write-WholeFile $StatusFile 'end'
    $thread=[Reader]::Go($StatusFile)
    try { foreach ($i in 1..150) { Write-WholeFile $StatusFile (('x'*20000)+"$i end") } } finally { [Reader]::Stop=$true; $thread.Join() }
    Assert-True ([Reader]::Good -gt 20 -and [Reader]::Bad -eq 0) "Read $([Reader]::Good) whole files and $([Reader]::Bad) broken ones"
    Assert-True ([IO.File]::ReadAllText($StatusFile).EndsWith('150 end')) 'The last status is missing'
    # Someone has the file open in a way that blocks a rename.
    $open=[IO.File]::Open($StatusFile,'Open','Read','Read')
    try { try { Write-WholeFile $StatusFile 'blocked' } catch {} } finally { $open.Dispose() }
    Write-Status 'connected' @{server='x'}
    Assert-True (([IO.File]::ReadAllText($StatusFile) | ConvertFrom-Json).stage -eq 'connected') 'No status after the file was in use'
    Assert-True (@(Get-ChildItem -LiteralPath $temp).Count -eq 1) 'A temporary file stayed behind'

    # ---- Latency samples move from the registry to a file of limited size
    $SettingsKey='HKCU:\fake'; $RouteFile=Join-Path $temp 'routes.ndjson'; $saved=@{}
    function Get-ItemProperty { param($LiteralPath,$Name,$ErrorAction) [pscustomobject]@{$Name=$saved[$Name]} }
    function Remove-ItemProperty { param($LiteralPath,$Name,$ErrorAction) $saved.Remove($Name) }
    function New-Sample([long]$Time) { [pscustomobject]@{time=$Time;relay='BRU-001';entry='BE';exit='nl-ams-wg-006';country='NL';transport='quic';ms=$null;jitter=$null;attempts=1;failed=1} }
    Assert-True (!@(Read-RouteSamples).Count) 'Samples out of nothing'
    $saved.RouteSamples='[{"time":3,"exit":"c"},{"time":2,"exit":"b"},{"time":1,"exit":"a"}]'
    Assert-True ((@(Read-RouteSamples 2).time -join ',') -eq '3,2') 'Samples in the registry are not read'
    Add-RouteSample (New-Sample 4)
    Assert-True ((@(Read-RouteSamples).time -join ',') -eq '4,3,2,1' -and !$saved.ContainsKey('RouteSamples')) 'Samples were not moved out of the registry'
    Add-RouteSample (New-Sample 5); [IO.File]::AppendAllText($RouteFile,"broken`n"); Add-RouteSample (New-Sample 6)
    Assert-True ((@(Read-RouteSamples 3).time -join ',') -eq '6,5,4') 'Wrong order, or stopped at a damaged line'
    [IO.File]::WriteAllText($RouteFile,((1..2000 | ForEach-Object { ConvertTo-Json (New-Sample $_) -Compress }) -join "`n")+"`n")
    Add-RouteSample (New-Sample 2001)
    $all=@(Read-RouteSamples)
    Assert-True ($all.Count -eq 720 -and $all[0].time -eq 2001 -and $all[719].time -eq 1282 -and [IO.File]::ReadAllLines($RouteFile).Count -eq 720) 'Not cut to the last 720 samples'

    # ---- A whole run of the helper. An unknown request is refused before anything about the VPN is touched.
    $env:LOCALAPPDATA=Join-Path $temp 'local'; $data=Join-Path $env:LOCALAPPDATA 'Hopscura'; $null=New-Item -ItemType Directory $data
    [IO.File]::WriteAllText("$data\request.json",'{"action":"nothing"}')
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $folder 'run.ps1') *> $null
    $status=[IO.File]::ReadAllText("$data\status.json") | ConvertFrom-Json
    Assert-True ($status.stage -eq 'error' -and $status.text -match 'nothing') "Unexpected end of a run: $($status.text)"
    Assert-True ([IO.File]::ReadAllText("$data\run.json") -match '"done":') 'The run did not say that it ended'
    Assert-True (!@(Get-ChildItem -LiteralPath $data -Filter *.tmp).Count) 'The run left a temporary file'
} finally { $env:LOCALAPPDATA=$keepLocal; Remove-Item -LiteralPath $temp -Recurse -Force }
'File checks passed'
