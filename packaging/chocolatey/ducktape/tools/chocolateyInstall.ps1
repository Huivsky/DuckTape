$ErrorActionPreference = 'Stop'

$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = 'https://github.com/Huivsky/DuckTape/releases/download/v0.7.5/DuckTape-Setup.exe'
    checksum64     = '53b0f154c711172108de51eb7ea6e1828750d989c4cfc44ab3ab02c921fef4e3'
    checksumType64 = 'sha256'
    softwareName   = 'DuckTape'
    silentArgs     = '/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey'
    validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
