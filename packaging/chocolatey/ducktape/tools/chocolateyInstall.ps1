$ErrorActionPreference = 'Stop'

$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = 'https://github.com/Huivsky/DuckTape/releases/download/v0.7.4/DuckTape-Setup.exe'
    checksum64     = 'fb718133560e7fd86e157bb1cc2f2ce21ae804fed48bbdf4e59846176e36444b'
    checksumType64 = 'sha256'
    softwareName   = 'DuckTape'
    silentArgs     = '/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey'
    validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
