# Builds Hopscura.exe, then the two release files: the Windows ZIP and the Stream Deck plugin.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$plugin='com.nimloft.obscura.sdPlugin'
function Read-Match([string]$File,[string]$Pattern) {
    $m=[regex]::Match([IO.File]::ReadAllText((Join-Path $root $File)),$Pattern)
    if (!$m.Success) { throw "No version found in $File" }
    $m.Groups[1].Value
}
& (Join-Path $PSScriptRoot 'engine.ps1') -Check
& (Join-Path $PSScriptRoot 'dnsproxy.ps1')
& (Join-Path $root 'gui\build.ps1')
$version=Read-Match "$plugin\manifest.json" '"Version"\s*:\s*"(\d+\.\d+\.\d+)'
$found=[ordered]@{
    'Hopscura.exe'=([version](Get-Item (Join-Path $root 'Hopscura.exe')).VersionInfo.FileVersion).ToString(3)
    'run.ps1'=Read-Match "$plugin\elevated\run.ps1" 'Helper version: (\d+\.\d+\.\d+)'
    'Hopscura.bat'=Read-Match 'Hopscura.bat' 'APP_VERSION=(\d+\.\d+\.\d+)'
    'CHANGELOG.md'=Read-Match 'CHANGELOG.md' '## Hopscura (\d+\.\d+\.\d+)'
}
foreach ($name in $found.Keys) { if ($found[$name] -ne $version) { throw "$name is $($found[$name]), but the plugin is $version" } }

Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
function Pack([string]$Out,[string[]]$Items) {
    $path=Join-Path $root $Out
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    $zip=[IO.Compression.ZipFile]::Open($path,'Create')
    try {
        foreach ($item in $Items) {
            $full=Join-Path $root $item
            $files=if (Test-Path -LiteralPath $full -PathType Container) { Get-ChildItem -LiteralPath $full -Recurse -File } else { Get-Item -LiteralPath $full }
            foreach ($f in $files) {
                $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$f.FullName,$f.FullName.Substring($root.Length+1).Replace('\','/'))
            }
        }
    } finally { $zip.Dispose() }
    "$((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash)  $Out"
}
Pack 'com.nimloft.obscura.streamDeckPlugin' $plugin
Pack "Hopscura-$version-Windows-x64.zip" 'Hopscura.exe','Hopscura.bat','README.md','CHANGELOG.md','LICENSE','docs',$plugin
# Last, so that a warning is seen. It does not stop the release.
try { & (Join-Path $PSScriptRoot 'entry-hosts.ps1') } catch { Write-Warning "The companies of the entry servers were not checked: $($_.Exception.Message)" }
