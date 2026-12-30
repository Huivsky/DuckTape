#Requires -Version 5.1
<#
.SYNOPSIS
    Compiles the small in-app uninstaller with version metadata taken from the app project.
.PARAMETER OutputPath
    Path to the compiled DuckTapeUninstall.exe.
#>
param(
    [Parameter(Mandatory = $true)][string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repo 'src\DuckTape\DuckTape.csproj'
$uninstallerSource = Join-Path $repo 'installer\DuckTape.Uninstall\Program.cs'
$sharedInstallSource = Join-Path $repo 'installer\Shared\InstallFiles.cs'
$uninstallerManifest = Join-Path $repo 'installer\DuckTape.Uninstall\app.manifest'
$icon = Join-Path $repo 'src\DuckTape\Assets\DuckTape.ico'
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)

$projectXml = Get-Content -LiteralPath $appProject -Raw -Encoding UTF8
$versionMatch = [regex]::Match($projectXml, '<Version>([^<]+)</Version>')
if (-not $versionMatch.Success) {
    throw "Cannot read <Version> from $appProject"
}
$version = $versionMatch.Groups[1].Value.Trim()
if ($version -notmatch '^\d+(\.\d+){1,3}$') {
    throw "Unsupported project version '$version' for uninstaller assembly metadata"
}
$numericVersion = $version
while (($numericVersion -split '\.').Count -lt 4) {
    $numericVersion += '.0'
}

$cscCandidates = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
)
$csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) {
    throw 'System csc.exe from .NET Framework 4.x was not found.'
}

$outputDir = Split-Path -Parent $output
if (-not [string]::IsNullOrWhiteSpace($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}

$versionFile = Join-Path ([System.IO.Path]::GetTempPath()) ('DuckTape.Uninstall.Version.' + [Guid]::NewGuid().ToString('N') + '.cs')
$versionSource = @"
using System.Reflection;
[assembly: AssemblyVersion("$numericVersion")]
[assembly: AssemblyFileVersion("$numericVersion")]
[assembly: AssemblyInformationalVersion("$version")]
"@
try {
    [System.IO.File]::WriteAllText($versionFile, $versionSource + "`n", (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Compiling DuckTapeUninstall.exe ($version)..."
    & $csc '/nologo' '/target:winexe' '/optimize+' '/platform:anycpu' `
        "/win32icon:$icon" "/win32manifest:$uninstallerManifest" "/out:$output" `
        '/r:System.dll' '/r:System.Core.dll' '/r:System.Drawing.dll' '/r:System.Windows.Forms.dll' `
        $sharedInstallSource $uninstallerSource $versionFile
    if ($LASTEXITCODE -ne 0) {
        throw "csc.exe exited with code $LASTEXITCODE"
    }
}
finally {
    if (Test-Path -LiteralPath $versionFile) {
        Remove-Item -LiteralPath $versionFile -Force -ErrorAction SilentlyContinue
    }
}
