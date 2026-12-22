#Requires -Version 5.1
<#
.SYNOPSIS
    Builds DuckTape-Setup.exe: publishes the portable DuckTape build, compiles the
    small in-app uninstaller, packs both into the setup payload, embeds it and
    writes the update.json manifest next to the setup.
.PARAMETER SkipPublish
    Reuse the existing dist\DuckTape-win-x64-portable output instead of publishing.
.PARAMETER Configuration
    Build configuration for both the app and the setup program (Release by default).
#>
param(
    [string]$Configuration = 'Release',
    [switch]$SkipPublish
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$portableDir = Join-Path $repo 'dist\DuckTape-win-x64-portable'
$artifacts = Join-Path $repo 'artifacts\installer'
$payloadDir = Join-Path $artifacts 'payload'
$setupOut = Join-Path $artifacts 'publish'
$setupPayload = Join-Path $repo 'installer\DuckTape.Setup\payload\DuckTape.payload.zip'
$uninstallerSource = Join-Path $repo 'installer\DuckTape.Uninstall\Program.cs'
$uninstallerManifest = Join-Path $repo 'installer\DuckTape.Uninstall\app.manifest'
$icon = Join-Path $repo 'src\DuckTape\Assets\DuckTape.ico'
$distSetup = Join-Path $repo 'dist\DuckTape-Setup.exe'
$distManifest = Join-Path $repo 'dist\update.json'
$appProject = Join-Path $repo 'src\DuckTape\DuckTape.csproj'
$notesFile = Join-Path $repo 'tools\update-notes.json'

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)][string]$Exe,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )
    & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Exe exited with code $LASTEXITCODE"
    }
}

if (-not $SkipPublish) {
    Write-Host 'Publishing portable DuckTape (self-contained, single file)...'
    Invoke-Checked -Exe 'dotnet' -Arguments @(
        'publish', (Join-Path $repo 'src\DuckTape\DuckTape.csproj'),
        '-c', $Configuration, '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-o', $portableDir
    )
}

$requiredPortable = @(
    'DuckTape.exe',
    'LICENSE',
    'THIRD-PARTY-NOTICES.md',
    'DOTNET-LICENSE.txt',
    'DOTNET-THIRD-PARTY-NOTICES.txt'
)
foreach ($file in $requiredPortable) {
    $path = Join-Path $portableDir $file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Portable build is incomplete: missing $path. Publish it first: dotnet publish src\DuckTape\DuckTape.csproj -c $Configuration -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\DuckTape-win-x64-portable"
    }
}

if (Test-Path -LiteralPath $artifacts) {
    Remove-Item -LiteralPath $artifacts -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $payloadDir | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $setupPayload) | Out-Null

$cscCandidates = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
)
$csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) {
    throw 'System csc.exe from .NET Framework 4.x was not found.'
}

Write-Host 'Compiling DuckTapeUninstall.exe...'
$uninstallerOut = Join-Path $payloadDir 'DuckTapeUninstall.exe'
Invoke-Checked -Exe $csc -Arguments @(
    '/nologo', '/target:winexe', '/optimize+', '/platform:anycpu',
    "/win32icon:$icon", "/win32manifest:$uninstallerManifest", "/out:$uninstallerOut",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    $uninstallerSource
)

foreach ($file in @('DuckTape.exe', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'DOTNET-LICENSE.txt', 'DOTNET-THIRD-PARTY-NOTICES.txt')) {
    Copy-Item -LiteralPath (Join-Path $portableDir $file) -Destination (Join-Path $payloadDir $file) -Force
}

Write-Host 'Packing payload...'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path -LiteralPath $setupPayload) {
    Remove-Item -LiteralPath $setupPayload -Force
}
$payloadStream = [System.IO.Compression.ZipFile]::Open($setupPayload, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $payloadDir -File | Sort-Object Name) {
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $payloadStream,
            $file.FullName,
            $file.Name,
            [System.IO.Compression.CompressionLevel]::Optimal)
    }
}
finally {
    $payloadStream.Dispose()
}

Write-Host 'Publishing DuckTape-Setup.exe (self-contained, single file)...'
Invoke-Checked -Exe 'dotnet' -Arguments @(
    'publish', (Join-Path $repo 'installer\DuckTape.Setup\DuckTape.Setup.csproj'),
    '-c', $Configuration, '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-o', $setupOut
)

$builtSetup = Join-Path $setupOut 'DuckTape-Setup.exe'
if (-not (Test-Path -LiteralPath $builtSetup -PathType Leaf)) {
    throw "Setup build is missing $builtSetup"
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $distSetup) | Out-Null
Copy-Item -LiteralPath $builtSetup -Destination $distSetup -Force

$setupInfo = Get-Item -LiteralPath $distSetup
$payloadInfo = Get-Item -LiteralPath $setupPayload
$uninstallerInfo = Get-Item -LiteralPath $uninstallerOut

# Манифест обновления: версия из проекта, заметки RU/EN из tools\update-notes.json,
# размер и SHA-256 берутся из только что собранного установщика.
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
$setupHash = (Get-FileHash -LiteralPath $distSetup -Algorithm SHA256).Hash.ToLowerInvariant()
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
[System.IO.File]::WriteAllText($distManifest, $manifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))
$manifestHash = (Get-FileHash -LiteralPath $distManifest -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ("DuckTapeUninstall.exe: {0:N0} bytes" -f $uninstallerInfo.Length)
Write-Host ("Payload zip:            {0:N0} bytes" -f $payloadInfo.Length)
Write-Host ("DuckTape-Setup.exe:     {0:N0} bytes -> {1}" -f $setupInfo.Length, $distSetup)
Write-Host ("update.json:            version {0}, setup SHA-256 {1} -> {2}" -f $appVersion, $setupHash, $distManifest)
Write-Host ("update.json SHA-256:    {0}" -f $manifestHash)
