<# The notes of a release: the chapter of CHANGELOG.md for the version of Pouch.exe, then how to check the file. #>
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Built, [string]$Tag)
$ErrorActionPreference = 'Stop'
$version = (Get-Item -LiteralPath $Exe).VersionInfo.FileVersion
if ($Tag -and $Tag -ne "v$version") { throw "The tag is $Tag, but src/Assembly.cs says $version." }
$text = [IO.File]::ReadAllText("$PSScriptRoot\..\CHANGELOG.md").Replace("`r`n", "`n")
$chapter = [regex]::Match($text, "(?ms)^## $([regex]::Escape($version))\s*?\n(.*?)(?=^## |\z)").Groups[1].Value.Trim()
if (-not $chapter) { throw "CHANGELOG.md has no chapter ""## $version""." }
$repo = $env:GITHUB_REPOSITORY ?? 'crn-theo/pouch-for-windows'
$hash = (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash.ToLowerInvariant()
@"
$chapter

``Pouch.exe`` is not signed, so Windows may warn you: the README says what to do. To check the file, run ``Get-FileHash .\Pouch.exe`` and compare:

``````
$hash
``````

GitHub signs where this file was made. To check that it comes from the sources of this release: ``gh attestation verify Pouch.exe --repo $repo``

$Built
"@
