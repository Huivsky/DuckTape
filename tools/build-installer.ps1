#Requires -Version 5.1
<#
.SYNOPSIS
    Builds DuckTape-Setup.exe: publishes the portable DuckTape build, compiles the
    small in-app uninstaller, packs both into the setup payload, embeds it and
    writes the update.json manifest next to the setup.
.PARAMETER SkipPublish
    Reuse the existing dist\DuckTape-win-x64-portable output instead of publishing.
.PARAMETER SkipManifest
    Do not write update.json. Used before SignPath signs the setup, because the
    manifest must describe the final signed installer.
.PARAMETER PortableExePath
    Use this DuckTape.exe instead of the one from dist\DuckTape-win-x64-portable.
    The signed release workflow passes the SignPath-signed app here.
.PARAMETER UninstallerPath
    Use this already compiled (for example signed) DuckTapeUninstall.exe instead
    of compiling a fresh uninstaller.
.PARAMETER Configuration
    Build configuration for both the app and the setup program (Release by default).
#>
param(
    [string]$Configuration = 'Release',
    [switch]$SkipPublish,
    [switch]$SkipManifest,
    [string]$PortableExePath,
    [string]$UninstallerPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$portableDir = Join-Path $repo 'dist\DuckTape-win-x64-portable'
$artifacts = Join-Path $repo 'artifacts\installer'
$payloadDir = Join-Path $artifacts 'payload'
$setupOut = Join-Path $artifacts 'publish'
$setupPayload = Join-Path $repo 'installer\DuckTape.Setup\payload\DuckTape.payload.zip'
$distSetup = Join-Path $repo 'dist\DuckTape-Setup.exe'
$distManifest = Join-Path $repo 'dist\update.json'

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

function Resolve-FullPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'publish-portable.ps1') -Configuration $Configuration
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
        throw "Portable build is incomplete: missing $path. Publish it first with tools\publish-portable.ps1"
    }
}

$portableExe = Join-Path $portableDir 'DuckTape.exe'
if (-not [string]::IsNullOrWhiteSpace($PortableExePath)) {
    $portableExe = Resolve-FullPath $PortableExePath
}
if (-not (Test-Path -LiteralPath $portableExe -PathType Leaf)) {
    throw "DuckTape.exe to package is missing: $portableExe"
}

if (Test-Path -LiteralPath $artifacts) {
    Remove-Item -LiteralPath $artifacts -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $payloadDir | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $setupPayload) | Out-Null

$payloadUninstaller = Join-Path $payloadDir 'DuckTapeUninstall.exe'
if ([string]::IsNullOrWhiteSpace($UninstallerPath)) {
    & (Join-Path $PSScriptRoot 'build-uninstaller.ps1') -OutputPath $payloadUninstaller
    $uninstallerOut = $payloadUninstaller
}
else {
    $uninstallerOut = Resolve-FullPath $UninstallerPath
    if (-not (Test-Path -LiteralPath $uninstallerOut -PathType Leaf)) {
        throw "DuckTapeUninstall.exe to package is missing: $uninstallerOut"
    }
    Copy-Item -LiteralPath $uninstallerOut -Destination $payloadUninstaller -Force
}

Copy-Item -LiteralPath $portableExe -Destination (Join-Path $payloadDir 'DuckTape.exe') -Force
foreach ($file in @('LICENSE', 'THIRD-PARTY-NOTICES.md', 'DOTNET-LICENSE.txt', 'DOTNET-THIRD-PARTY-NOTICES.txt')) {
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

Write-Host ("DuckTapeUninstall.exe: {0:N0} bytes" -f $uninstallerInfo.Length)
Write-Host ("Payload zip:            {0:N0} bytes" -f $payloadInfo.Length)
Write-Host ("DuckTape-Setup.exe:     {0:N0} bytes -> {1}" -f $setupInfo.Length, $distSetup)

if (-not $SkipManifest) {
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'write-update-manifest.ps1') -SetupPath $distSetup -OutputPath $distManifest
    if ($LASTEXITCODE -ne 0) {
        throw "write-update-manifest.ps1 exited with code $LASTEXITCODE"
    }
}
else {
    Write-Host 'update.json: skipped, run tools\write-update-manifest.ps1 after signing.'
}
