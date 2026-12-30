#Requires -Version 5.1
<#
.SYNOPSIS
    Updates Scoop, Chocolatey and WinGet manifests for the current DuckTape version.
.DESCRIPTION
    Reads the version from src\DuckTape\DuckTape.csproj, gets the installer SHA-256 from a
    released update.json or an explicit value, and updates:
      - packaging\scoop\ducktape.json
      - packaging\chocolatey\ducktape\ducktape.nuspec
      - packaging\chocolatey\ducktape\tools\chocolateyInstall.ps1
      - packaging\winget\<version>\* (copied from the previous version directory)
    Run after the GitHub Release is published. The script does not push manifests or packages.
    Package-manager arguments such as /managed scoop, /managed winget and /managed chocolatey
    are preserved and checked during the update.
.PARAMETER Version
    Version to write. Defaults to <Version> from DuckTape.csproj and must match it.
.PARAMETER Sha256
    Installer SHA-256. If omitted, update.json is read from UpdateManifestPath or from the
    published GitHub Release.
.PARAMETER UpdateManifestPath
    Local update.json to read the version and installer SHA-256 from.
.PARAMETER RepoRoot
    Repository root. Defaults to the parent of the tools directory.
.PARAMETER Force
    Overwrite an existing packaging\winget\<version> directory.
.PARAMETER SkipValidation
    Skip winget validate when WinGet is installed.
.EXAMPLE
    pwsh -NoProfile -File tools\update-distribution.ps1
.EXAMPLE
    pwsh -NoProfile -File tools\update-distribution.ps1 -UpdateManifestPath dist\update.json
#>
param(
    [string]$Version,
    [string]$Sha256,
    [string]$UpdateManifestPath,
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [switch]$Force,
    [switch]$SkipValidation
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-Text {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "File not found: $Path"
    }
    return [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
}

function Write-Text {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Text
    )
    $dir = Split-Path -Parent $Path
    if (-not [string]::IsNullOrWhiteSpace($dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Replace-Required {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory = $true)][string]$Pattern,
        [Parameter(Mandatory = $true)][string]$Replacement,
        [Parameter(Mandatory = $true)][string]$Description,
        [switch]$FirstOnly
    )
    if ([regex]::Matches($Text, $Pattern).Count -eq 0) {
        throw "Expected value not found: $Description"
    }
    $regex = [regex]::new($Pattern)
    if ($FirstOnly) {
        return $regex.Replace($Text, $Replacement, 1)
    }
    return $regex.Replace($Text, $Replacement)
}

function ConvertTo-ManifestPayload {
    param([Parameter(Mandatory = $true)]$Object)
    if ($null -ne $Object.PSObject.Properties['payload'] -and $null -ne $Object.PSObject.Properties['signature']) {
        $payloadBytes = [Convert]::FromBase64String([string]$Object.payload)
        return ([System.Text.Encoding]::UTF8.GetString($payloadBytes) | ConvertFrom-Json)
    }
    return $Object
}

function Assert-Hash {
    param([Parameter(Mandatory = $true)][string]$Value, [string]$Source)
    $value = $Value.Trim().ToLowerInvariant()
    if ($value -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid SHA-256 from $Source"
    }
    return $value
}

$repo = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RepoRoot)
$appProject = Join-Path $repo 'src\DuckTape\DuckTape.csproj'
$projectXml = Read-Text $appProject
$versionMatch = [regex]::Match($projectXml, '<Version>([^<]+)</Version>')
if (-not $versionMatch.Success) {
    throw "Cannot read <Version> from $appProject"
}
$appVersion = $versionMatch.Groups[1].Value.Trim()
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $appVersion
}
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') {
    throw "Invalid version: $Version"
}
if ($Version -ne $appVersion) {
    throw "Version $Version does not match <Version>$appVersion</Version> in $appProject"
}

$tag = "v$Version"
$downloadUrl = "https://github.com/Huivsky/DuckTape/releases/download/$tag/DuckTape-Setup.exe"
$releaseUrl = "https://github.com/Huivsky/DuckTape/releases/tag/$tag"

if (-not [string]::IsNullOrWhiteSpace($Sha256)) {
    $installerSha256 = Assert-Hash $Sha256 'the -Sha256 parameter'
}
else {
    if (-not [string]::IsNullOrWhiteSpace($UpdateManifestPath)) {
        $manifestPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($UpdateManifestPath)
        $manifest = ConvertTo-ManifestPayload ((Read-Text $manifestPath) | ConvertFrom-Json)
        $manifestSource = $manifestPath
    }
    else {
        if ([Net.ServicePointManager]::SecurityProtocol -band [Net.SecurityProtocolType]::Tls12) {
            # TLS 1.2 is already enabled; keep the current setting.
        }
        else {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        }
        $manifestUrl = "https://github.com/Huivsky/DuckTape/releases/download/$tag/update.json"
        $manifest = ConvertTo-ManifestPayload (Invoke-RestMethod -Uri $manifestUrl -Headers @{ 'User-Agent' = 'DuckTape-distribution' })
        $manifestSource = $manifestUrl
    }
    if ([string]$manifest.version -ne $Version) {
        throw "update.json version '$($manifest.version)' does not match $Version ($manifestSource)"
    }
    $installerSha256 = Assert-Hash ([string]$manifest.setup.sha256) "$manifestSource setup.sha256"
}

$updates = [ordered]@{}
$expectedInstallerUrl = "https://github.com/Huivsky/DuckTape/releases/download/v[^/]+/DuckTape-Setup\.exe"

# Scoop
$scoopPath = Join-Path $repo 'packaging\scoop\ducktape.json'
$scoop = Read-Text $scoopPath
$scoop = Replace-Required $scoop '("version"\s*:\s*")[^"]*(")' ('${1}' + $Version + '${2}') 'Scoop version'
$scoop = Replace-Required $scoop '(?m)^(\s*"url"\s*:\s*")[^"]*(")' ('${1}' + $downloadUrl + '${2}') 'Scoop installer url' -FirstOnly
$scoop = Replace-Required $scoop '(?m)^(\s*"hash"\s*:\s*")[0-9a-fA-F]{64}(")' ('${1}' + $installerSha256 + '${2}') 'Scoop installer hash' -FirstOnly
if ($scoop -notmatch '"/managed"') {
    throw "Scoop manifest is missing the /managed scoop args: $scoopPath"
}
if ($scoop -notmatch 'releases/download/v\$version/DuckTape-Setup\.exe' -or $scoop -notmatch 'releases/download/v\$version/update\.json') {
    throw "Scoop autoupdate placeholders were not preserved: $scoopPath"
}
try {
    $null = $scoop | ConvertFrom-Json
}
catch {
    throw "Updated Scoop manifest is not valid JSON: $scoopPath"
}
$updates[$scoopPath] = $scoop

# Chocolatey
$nuspecPath = Join-Path $repo 'packaging\chocolatey\ducktape\ducktape.nuspec'
$nuspec = Read-Text $nuspecPath
$nuspec = Replace-Required $nuspec '(<version>)[^<]*(</version>)' ('${1}' + $Version + '${2}') 'Chocolatey nuspec version'
$nuspec = Replace-Required $nuspec '(<releaseNotes>)[^<]*(</releaseNotes>)' ('${1}' + $releaseUrl + '${2}') 'Chocolatey nuspec releaseNotes'
try {
    [xml]$null = $nuspec
}
catch {
    throw "Updated Chocolatey nuspec is not valid XML: $nuspecPath"
}
$updates[$nuspecPath] = $nuspec

$installPath = Join-Path $repo 'packaging\chocolatey\ducktape\tools\chocolateyInstall.ps1'
$install = Read-Text $installPath
$install = Replace-Required $install "(url64bit\s*=\s*')[^']*(')" ('${1}' + $downloadUrl + '${2}') 'Chocolatey url64bit'
$install = Replace-Required $install "(checksum64\s*=\s*')[^']*(')" ('${1}' + $installerSha256 + '${2}') 'Chocolatey checksum64'
if ($install -notmatch '/managed\s+chocolatey') {
    throw "Chocolatey install script is missing /managed chocolatey: $installPath"
}
$parseErrors = $null
[void][System.Management.Automation.Language.Parser]::ParseInput($install, [ref]$null, [ref]$parseErrors)
if ($null -ne $parseErrors -and $parseErrors.Count -gt 0) {
    throw "Updated chocolateyInstall.ps1 has syntax errors: $($parseErrors[0].Message)"
}
$updates[$installPath] = $install

# WinGet
$wingetRoot = Join-Path $repo 'packaging\winget'
$targetDir = Join-Path $wingetRoot $Version
$previousDir = Get-ChildItem -LiteralPath $wingetRoot -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and $_.Name -ne $Version } |
    Sort-Object { [version]$_.Name } -Descending |
    Select-Object -First 1
if ($null -eq $previousDir) {
    throw "No previous WinGet manifest directory found under $wingetRoot"
}
if ((Test-Path -LiteralPath $targetDir) -and -not $Force) {
    throw "WinGet directory already exists: $targetDir. Use -Force to overwrite it."
}

$wingetFiles = @(
    'Hoovsky.DuckTape.yaml',
    'Hoovsky.DuckTape.installer.yaml',
    'Hoovsky.DuckTape.locale.en-US.yaml',
    'Hoovsky.DuckTape.locale.ru-RU.yaml'
)
foreach ($file in $wingetFiles) {
    $sourcePath = Join-Path $previousDir.FullName $file
    $text = Read-Text $sourcePath
    $text = Replace-Required $text '(?m)^(PackageVersion:\s*)[^\r\n]*' ('${1}' + $Version) "$file PackageVersion"
    if ($file -eq 'Hoovsky.DuckTape.installer.yaml') {
        $text = Replace-Required $text '(?m)^(\s*InstallerUrl:\s*)[^\r\n]*' ('${1}' + $downloadUrl) "$file InstallerUrl"
        $text = Replace-Required $text '(?m)^(\s*InstallerSha256:\s*)[^\r\n]*' ('${1}' + $installerSha256.ToUpperInvariant()) "$file InstallerSha256"
        $text = Replace-Required $text '(?m)^(\s*DisplayVersion:\s*)[^\r\n]*' ('${1}' + $Version) "$file DisplayVersion"
        if (($text -split '/managed winget').Count -lt 3) {
            throw "WinGet installer manifest is missing /managed winget switches: $file"
        }
    }
    if ($file -eq 'Hoovsky.DuckTape.locale.en-US.yaml') {
        $text = Replace-Required $text '(?m)^(ReleaseNotesUrl:\s*)[^\r\n]*' ('${1}' + $releaseUrl) "$file ReleaseNotesUrl"
    }
    if ($file -eq 'Hoovsky.DuckTape.installer.yaml' -and $text -notmatch [regex]::Escape($installerSha256.ToUpperInvariant())) {
        throw "Updated installer manifest does not contain the expected SHA-256"
    }
    $updates[(Join-Path $targetDir $file)] = $text
}

if ((Test-Path -LiteralPath $targetDir) -and $Force) {
    Remove-Item -LiteralPath $targetDir -Recurse -Force
}
foreach ($entry in $updates.GetEnumerator()) {
    Write-Text -Path $entry.Key -Text $entry.Value
    Write-Host ("updated: {0}" -f $entry.Key.Substring($repo.Length).TrimStart('\', '/'))
}

if (-not $SkipValidation) {
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if ($null -ne $winget) {
        & $winget.Source validate --manifest $targetDir
        if ($LASTEXITCODE -ne 0) {
            throw "winget validate failed with exit code $LASTEXITCODE"
        }
        Write-Host 'winget validate: OK'
    }
    else {
        Write-Warning 'winget is not installed; skipped winget validate.'
    }
}

Write-Host ("Distribution manifests updated for {0} (SHA-256 {1})" -f $Version, $installerSha256)
Write-Host 'Next: review git diff, copy scoop manifest to bucket repo, pack/push Chocolatey, submit WinGet PR.'
