param([switch]$Preview)
$ErrorActionPreference='Stop'
$framework=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@('System.dll','System.Core.dll','System.Security.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$flags=@('/nologo','/optimize+','/platform:x64','/codepage:65001',"/resource:$PSScriptRoot\Window.xaml,Window.xaml")
$icon=Join-Path $PSScriptRoot 'Hopscura.ico'
$flags+="/win32icon:$icon"
$flags+="/resource:$PSScriptRoot\..\com.nimloft.obscura.sdPlugin\imgs\plugin.png,brand.png"
$flags+=@($refs | ForEach-Object { "/reference:$framework\$_" })
if ($Preview) {
    $null=New-Item -ItemType Directory -Path "$PSScriptRoot\..\backup" -Force
    $flags+='/define:PREVIEW','/target:exe',"/out:$PSScriptRoot\..\backup\Preview.exe"
} else {
    $flags+='/target:winexe',"/out:$PSScriptRoot\..\Hopscura.exe"
}
& "$framework\csc.exe" @flags @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter *.cs | ForEach-Object { $_.FullName })
if ($LASTEXITCODE) { throw 'Desktop build failed' }
