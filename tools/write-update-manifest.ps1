#Requires -Version 7.0
<#
.SYNOPSIS
    Writes a signed update.json for the final installer file, size and SHA-256 included.
.DESCRIPTION
    The manifest payload is signed with ECDSA P-256 (SHA-256, IEEE P1363 signature) using an
    offline update signing key. The app verifies it with the public key embedded in UpdateFeed.cs.
    The private key comes from DUCKTAPE_UPDATE_SIGNING_KEY (PEM text or path to PEM), the CI
    UPDATE_SIGNING_KEY variable, or -PrivateKeyPath. The default local key path is
    %USERPROFILE%\.ducktape\update-signing-key.pem.
.PARAMETER SetupPath
    Path to the final DuckTape-Setup.exe. When SignPath is enabled this must be the signed file.
.PARAMETER OutputPath
    Path to the update.json manifest to write.
.PARAMETER PrivateKeyPath
    Path to the ECDSA P-256 private key PEM. Defaults to DUCKTAPE_UPDATE_SIGNING_KEY or the local key.
#>
param(
    [Parameter(Mandatory = $true)][string]$SetupPath,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$PrivateKeyPath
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

$keyMaterial = [string]$env:DUCKTAPE_UPDATE_SIGNING_KEY
if ([string]::IsNullOrWhiteSpace($keyMaterial)) {
    $keyMaterial = [string]$env:UPDATE_SIGNING_KEY
}
if ([string]::IsNullOrWhiteSpace($keyMaterial)) {
    $keyPath = $PrivateKeyPath
    if ([string]::IsNullOrWhiteSpace($keyPath)) {
        $keyPath = Join-Path (Join-Path $HOME '.ducktape') 'update-signing-key.pem'
    }
    else {
        $keyPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($keyPath)
    }
    if (-not (Test-Path -LiteralPath $keyPath -PathType Leaf)) {
        throw "Update signing key is missing: $keyPath. Set DUCKTAPE_UPDATE_SIGNING_KEY (or UPDATE_SIGNING_KEY in CI) or place the key there."
    }
    $keyMaterial = [System.IO.File]::ReadAllText($keyPath)
}
elseif (-not $keyMaterial.TrimStart().StartsWith('-----BEGIN')) {
    $envPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($keyMaterial.Trim())
    if (-not (Test-Path -LiteralPath $envPath -PathType Leaf)) {
        throw "DUCKTAPE_UPDATE_SIGNING_KEY must contain PEM text or point to an existing PEM file."
    }
    $keyMaterial = [System.IO.File]::ReadAllText($envPath)
}

$setupInfo = Get-Item -LiteralPath $setup
$setupHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$publishedAt = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$payload = [ordered]@{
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
$payloadJson = ($payload | ConvertTo-Json -Depth 5 -Compress)
$payloadBytes = [System.Text.Encoding]::UTF8.GetBytes($payloadJson)

$ecdsa = [System.Security.Cryptography.ECDsa]::Create()
try {
    $ecdsa.ImportFromPem($keyMaterial)
    $signature = $ecdsa.SignData(
        $payloadBytes,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
}
finally {
    $ecdsa.Dispose()
}

# Плоские поля нужны для обновления со старых версий (0.7.2 и 0.7.3): они читают
# version/notes/setup напрямую и не знают про подписанный конверт. Новые версии
# проверяют подпись payload и не доверяют этим полям.
$envelope = [ordered]@{
    schema = 1
    version = $payload.version
    publishedAt = $payload.publishedAt
    channel = $payload.channel
    notes = $payload.notes
    setup = $payload.setup
    payload = [Convert]::ToBase64String($payloadBytes)
    signature = [Convert]::ToBase64String($signature)
}
$manifestJson = ($envelope | ConvertTo-Json -Depth 4) -replace "`r`n", "`n"

$outputDir = Split-Path -Parent $output
if (-not [string]::IsNullOrWhiteSpace($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}
[System.IO.File]::WriteAllText($output, $manifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))
$manifestHash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ("DuckTape-Setup.exe:     {0:N0} bytes, SHA-256 {1} -> {2}" -f $setupInfo.Length, $setupHash, $setup)
Write-Host ("update.json:            version {0}, signed, SHA-256 {1} -> {2}" -f $appVersion, $manifestHash, $output)
