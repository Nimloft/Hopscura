# Puts dnsproxy for Windows in the plugin's folder: the version that setup.ps1 names, checked against the hash there.
# -From: a dnsproxy.exe that is on this PC already. Otherwise it comes from the project's release on GitHub.
param([string]$From)
$ErrorActionPreference='Stop'
$folder=Join-Path (Split-Path $PSScriptRoot) 'com.nimloft.obscura.sdPlugin\elevated'
$setup=[IO.File]::ReadAllText((Join-Path $folder 'setup.ps1'))
$version=[regex]::Match($setup,"'dnsproxy-(\d+\.\d+\.\d+)\.exe'").Groups[1].Value; $hash=[regex]::Match($setup,"proxyHash = '([0-9a-f]{64})'").Groups[1].Value
if (!$version -or !$hash) { throw 'setup.ps1 names no dnsproxy version.' }
$target=Join-Path $folder "dnsproxy-$version.exe"
function Test-File([string]$Path) { (Test-Path -LiteralPath $Path) -and (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $hash }
if (!(Test-File $target)) {
    $temp=Join-Path ([IO.Path]::GetTempPath()) "dnsproxy-$([guid]::NewGuid().ToString('N'))"
    try {
        if (!$From) {
            $null=New-Item -ItemType Directory -Path $temp
            [Net.ServicePointManager]::SecurityProtocol=[Net.ServicePointManager]::SecurityProtocol -bor 3072
            $web=New-Object Net.WebClient
            $web.DownloadFile("https://github.com/AdguardTeam/dnsproxy/releases/download/v$version/dnsproxy-windows-amd64-v$version.zip","$temp\d.zip")
            Expand-Archive -LiteralPath "$temp\d.zip" -DestinationPath "$temp\x"
            $From="$temp\x\windows-amd64\dnsproxy.exe"
        }
        if (!(Test-File $From)) { throw "dnsproxy $version does not have the expected SHA-256." }
        Copy-Item -LiteralPath $From -Destination $target -Force
    } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force } }
}
"dnsproxy $version is in place."
