# Joins the files in engine/ into Hopscura.cmd, which has to be one file: it runs from any folder, and setup installs it as one.
# -Check changes nothing, and fails when Hopscura.cmd is not what the files in engine/ make.
param([switch]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$target=Join-Path $root 'com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd'
$parts=@(Get-ChildItem -LiteralPath (Join-Path $root 'engine') -Filter *.ps1 | Sort-Object Name)
if (!$parts.Count) { throw 'No files in engine.' }
$text=-join @($parts | ForEach-Object { [IO.File]::ReadAllText($_.FullName) })
if ([IO.File]::ReadAllText($target) -ceq $text) { 'Hopscura.cmd is up to date.'; return }
if ($Check) { throw 'Hopscura.cmd differs from the files in engine. Make the change in engine, then run tools/engine.ps1.' }
$errors=$null; $null=[Management.Automation.Language.Parser]::ParseInput($text,[ref]$null,[ref]$errors)
if ($errors) { throw "Hopscura.cmd was not changed: $($errors[0])" }
[IO.File]::WriteAllText($target,$text)
"Joined $($parts.Count) files into Hopscura.cmd."
