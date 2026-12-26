#Requires -Version 5.1
<#
.SYNOPSIS
    Writes update.json for the final installer file, size and SHA-256 included.
.PARAMETER SetupPath
    Path to the final DuckTape-Setup.exe. When SignPath is enabled this must be the signed file.
.PARAMETER OutputPath
    Path to the update.json manifest to write.
#>
param(
    [Parameter(Mandatory = $true)][string]$SetupPath,
    [Parameter(Mandatory = $true)][string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repo 'src\DuckTape\DuckTape.csproj'
$notesFile = Join-Path $repo 'tools\update-notes.json'
$setup = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SetupPath)
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)

if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) {
    throw "Installer is missing: $setup"
}

$projectXml = Get-Content -LiteralPath $appProject -Raw -Encoding UTF8
$versionMatch = [regex]::Match($projectXml, '<Version>([^<]+)</Version>')
if (-not $versionMatch.Success) {
    throw "Cannot read <Version> from $appProject"
}
$appVersion = $versionMatch.Groups[1].Value.Trim()

$notesAll = Get-Content -LiteralPath $notesFile -Raw -Encoding UTF8 | ConvertFrom-Json
$versionNotes = $notesAll.PSObject.Properties[$appVersion]
if ($null -eq $versionNotes) {
    throw "No release notes for version $appVersion in $notesFile"
}
$notesRu = @($versionNotes.Value.ru | ForEach-Object { [string]$_ } | Where-Object { $_.Trim().Length -gt 0 })
$notesEn = @($versionNotes.Value.en | ForEach-Object { [string]$_ } | Where-Object { $_.Trim().Length -gt 0 })
if ($notesRu.Count -eq 0 -or $notesEn.Count -eq 0) {
    throw "Release notes for version $appVersion must contain ru and en points"
}

$setupInfo = Get-Item -LiteralPath $setup
$setupHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$publishedAt = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$manifest = [ordered]@{
    schema = 1
    version = $appVersion
    publishedAt = $publishedAt
    channel = 'stable'
    notes = [ordered]@{
        ru = $notesRu
        en = $notesEn
    }
    setup = [ordered]@{
        url = "https://github.com/Huivsky/DuckTape/releases/download/v$appVersion/DuckTape-Setup.exe"
        size = [long]$setupInfo.Length
        sha256 = $setupHash
    }
}
$manifestJson = ($manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"

$outputDir = Split-Path -Parent $output
if (-not [string]::IsNullOrWhiteSpace($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}
[System.IO.File]::WriteAllText($output, $manifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))
$manifestHash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ("DuckTape-Setup.exe:     {0:N0} bytes, SHA-256 {1} -> {2}" -f $setupInfo.Length, $setupHash, $setup)
Write-Host ("update.json:            version {0}, SHA-256 {1} -> {2}" -f $appVersion, $manifestHash, $output)
