$ErrorActionPreference = 'Stop'

$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = 'https://github.com/Huivsky/DuckTape/releases/download/v0.7.2/DuckTape-Setup.exe'
    checksum64     = '7dd0964321bb3e0fa4535dde11bb233992c1a63ced6ad7c88387b4c157b6395f'
    checksumType64 = 'sha256'
    softwareName   = 'DuckTape'
    silentArgs     = '/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey'
    validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
