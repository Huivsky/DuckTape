$ErrorActionPreference = 'Stop'

$softwareName = 'DuckTape'
$key = Get-UninstallRegistryKey -SoftwareName $softwareName

if ($key.Count -eq 0) {
    Write-Warning "$softwareName has already been uninstalled by other means."
    return
}

if ($key.Count -gt 1) {
    Write-Warning "$($key.Count) matching uninstall keys found for $softwareName. Removing the first match."
}

$uninstallExe = ($key[0].UninstallString -replace '^"|"$', '').Trim()
if (-not (Test-Path -LiteralPath $uninstallExe -PathType Leaf)) {
    Write-Warning "Uninstaller not found at $uninstallExe. Skipping."
    return
}

Uninstall-ChocolateyPackage -PackageName $env:ChocolateyPackageName -FileType exe -File $uninstallExe -SilentArgs '/quiet' -ValidExitCodes @(0)
