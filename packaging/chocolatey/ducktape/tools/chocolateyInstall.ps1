$ErrorActionPreference = 'Stop'

$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = 'https://github.com/Huivsky/DuckTape/releases/download/v0.7.0/DuckTape-Setup.exe'
    checksum64     = '95c0d2d622f611ff237ece79efad7d2e33c0b98e1e493eadbff410d188cfbbf6'
    checksumType64 = 'sha256'
    softwareName   = 'DuckTape'
    silentArgs     = '/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey'
    validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
