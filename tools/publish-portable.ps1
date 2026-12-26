#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes the self-contained portable DuckTape build used by the installer.
.PARAMETER Configuration
    Build configuration for the portable app (Release by default).
#>
param(
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$portableDir = Join-Path $repo 'dist\DuckTape-win-x64-portable'

Write-Host 'Publishing portable DuckTape (self-contained, single file)...'
& dotnet publish (Join-Path $repo 'src\DuckTape\DuckTape.csproj') `
    '-c' $Configuration '-r' 'win-x64' '--self-contained' 'true' `
    '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' `
    '-o' $portableDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish exited with code $LASTEXITCODE"
}
