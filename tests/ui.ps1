# Presses every button, box, list, search result, tray item and shortcut in the app, connected, disconnected, blocked,
# before setup, while busy, and with the tips on Overview. The app is a copy with Windows, dialogs, the registry and the internet replaced by tests/ui.cs.
# Then every request it sent goes through the real run.ps1, with only the last step, the engine itself, replaced.
param([switch]$KeepResults,[string]$Scenes='connected,disconnected,blocked,setup,busy,tips,hosts')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$temp=Join-Path ([IO.Path]::GetTempPath()) "HopscuraUi$([guid]::NewGuid().ToString('N'))"
$framework=Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319'
function Assert-True($value,$why) { if (!$value) { throw $why } }
$null=New-Item -ItemType Directory "$temp\src"
$keepLocal=$env:LOCALAPPDATA
try {
    $changes=@(
        @('Microsoft\.Win32\.Registry\.(?=[GSCL])','Fake.'),@('(?<![\w.])Registry\.(?=[GSCL])','Fake.'),@('\bRegistryKey\b','FakeKey'),
        @('Environment\.GetFolderPath\(Environment\.SpecialFolder\.(LocalApplicationData|CommonApplicationData)\)','Fake.Folder'),
        @('(?<![\w.])Process\.Start\(','Fake.Start('),@('Process\.GetProcessesByName\(','Fake.None('),@('Clipboard\.SetText\(','Fake.Clip('),
        @('\b(dialog|d)\.ShowDialog\(window\)','Fake.File($1)'),@('WebRequest\.Create\(','Fake.Web('),@('new WebClient\(\)','Fake.Client()'),@('System\.Net\.Dns\.GetHostAddresses\(','Fake.Lookup('),
        @('int Choose\(string message,bool danger,params string\[\] actions\)\{','$0if(Fake.Folder!="")return Fake.Choose(message,actions);'),
        @('static void Drop\(ContextMenu menu,Button under\)\{','$0Fake.Did("menu");if(Fake.Folder!="")return;'),
        @('void Search\(\)\{','$0Fake.Did("search");if(Fake.Folder!="")return;'),
        @('void ShowMini\(bool \w+\)\{','$0Fake.Did("mini window");if(Fake.Folder!="")return;'),@('void Restore\(\)\{','$0Fake.Did("show the window");if(Fake.Folder!="")return;'),
        @('var taken=new List<string>\(\);if\(preview\)return taken;','var taken=new List<string>();if(Fake.Folder!="")return taken;'),
        @('void Safe\(Action a\)\{try\{a\(\);\}catch\(Exception e\)\{','$0Fake.Caught(e);'),@('try\{a\(\);if\(page==0\)UpdateOverview\(\);\}\s*catch\(Exception e\)\{','$0Fake.Caught(e);'),
        @('\[STAThread\] static void Main\(','static void RealMain('))
    $used=@{}
    foreach ($file in Get-ChildItem -LiteralPath "$root\gui" -Filter *.cs) {
        $code=[IO.File]::ReadAllText($file.FullName)
        foreach ($c in $changes) { if ($code -match $c[0]) { $used[$c[0]]=$true; $code=$code -replace $c[0],$c[1] } }
        # Nothing may reach the real thing.
        Assert-True ($code -cnotmatch '(?<!Fake)(?<![\w.])Registry\.|(?<!Fake\.)(?<![\w.])Process\.Start\(|Clipboard\.Set|(?<!Fake\.)WebRequest\.Create') "$($file.Name) still reaches Windows"
        [IO.File]::WriteAllText("$temp\src\$($file.Name)",$code,[Text.UTF8Encoding]::new($false))
    }
    foreach ($c in $changes) { Assert-True $used[$c[0]] "The app no longer has: $($c[0])" }
    Copy-Item -LiteralPath "$PSScriptRoot\ui.cs" -Destination "$temp\src\PressAll.cs"
    $refs=@('System.dll','System.Core.dll','System.Security.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object { "/reference:$framework\$_" }
    $out=& "$framework\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 /nowarn:0162,0618 /target:exe "/out:$temp\Ui.exe" "/resource:$root\gui\Window.xaml,Window.xaml" "/resource:$root\com.nimloft.obscura.sdPlugin\imgs\plugin.png,brand.png" $refs (Get-ChildItem -LiteralPath "$temp\src" -Filter *.cs | ForEach-Object { $_.FullName })
    Assert-True (!$LASTEXITCODE) ($out -join "`n")
    $elevated="$temp\com.nimloft.obscura.sdPlugin\elevated"; $null=New-Item -ItemType Directory $elevated
    Copy-Item -Path "$root\com.nimloft.obscura.sdPlugin\elevated\*" -Destination $elevated
    # One process for each situation, at the same time.
    $runs=foreach ($scene in $Scenes.Split(',')) {
        $home1="$temp\$scene"; $null=New-Item -ItemType Directory $home1
        $info=[Diagnostics.ProcessStartInfo]::new("$temp\Ui.exe",$scene); $info.UseShellExecute=$false; $info.CreateNoWindow=$true; $info.RedirectStandardOutput=$true
        $info.EnvironmentVariables['HOPSCURA_TEST']=$home1
        $p=[Diagnostics.Process]::Start($info); [pscustomobject]@{Scene=$scene; Process=$p; Output=$p.StandardOutput.ReadToEndAsync()}
    }
    foreach ($r in $runs) {
        if (!$r.Process.WaitForExit(300000)) { $r.Process.Kill(); throw "The app did not finish: $($r.Scene)" }
        Assert-True ($r.Process.ExitCode -eq 0) "$($r.Scene): $($r.Output.Result)"
    }
    $lines=@($runs | ForEach-Object { [IO.File]::ReadAllLines("$temp\$($_.Scene)\result.txt") })
    if ($KeepResults) { $null=New-Item -ItemType Directory -Force "$root\backup"; [IO.File]::WriteAllLines("$root\backup\ui.txt",[string[]]$lines) }
    $wrong=@($lines -match '^(BUG|DEAD)\t')
    Assert-True (!$wrong.Count) "$($wrong.Count) things went wrong:`n$(($wrong | Select-Object -First 40) -join "`n")"
    $late=@($lines -match 'ask .*NOTE (A VPN task is already running|Set up the background helper first)')
    Assert-True (!$late.Count) "Asked first and refused after: $($late | Select-Object -First 5)"
    # Turning the kill switch on keeps what was chosen about the local network, wherever it is turned on.
    $kill=@($lines -match '^REQUEST\t.*killswitch.*"on"')
    Assert-True ($kill.Count -and !($kill -match '"lan":true')) "Turning the kill switch on changed the local network choice: $kill"

    # ---- What the app sends is what the helper accepts, and each choice reaches a parameter of the engine
    $requests=@($lines -match '^REQUEST\t' -replace '^REQUEST\t' | Select-Object -Unique)
    $run=[IO.File]::ReadAllText("$root\com.nimloft.obscura.sdPlugin\elevated\run.ps1")
    $engine=[scriptblock]::Create([IO.File]::ReadAllText("$elevated\Hopscura.cmd"))
    $stub=[scriptblock]::Create($engine.Ast.ParamBlock.Extent.Text+"`r`n[IO.File]::WriteAllText(`$StatusFile,'{`"stage`":`"connected`"}')")
    $run=$run.Replace('& $tool','& $stub').Replace('exit 1','return').Replace('$PSScriptRoot',"'$elevated'").Replace('$PSCommandPath',"'$elevated\run.ps1'").Replace("'HKCU:\Software\Hopscura'","'HKCU:\Software\HopscuraNone'")
    $run=[scriptblock]::Create($run)
    $env:LOCALAPPDATA="$temp\helper"; $data="$temp\helper\Hopscura"; $null=New-Item -ItemType Directory $data
    foreach ($r in $requests) {
        [IO.File]::WriteAllText("$data\request.json",$r); [IO.File]::Delete("$data\status.json")
        & $run *> $null
        $end=[IO.File]::ReadAllText("$data\status.json") | ConvertFrom-Json
        Assert-True ($end.stage -eq 'connected') "The helper refuses what the app sends: $r - $($end.text)"
    }
    $pressed=0; foreach ($l in $lines -match '^PRESSED\t') { $pressed+=[int]$l.Split("`t")[1] }
    "UI checks passed: $pressed presses, $($requests.Count) different requests"
} finally {
    $env:LOCALAPPDATA=$keepLocal
    foreach ($r in $runs) { if (!$r.Process.HasExited) { $r.Process.Kill(); $r.Process.WaitForExit() } }
    Remove-Item -LiteralPath $temp -Recurse -Force
}
