$ErrorActionPreference = 'Stop'

$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = 'https://github.com/Huivsky/DuckTape/releases/download/v0.7.1/DuckTape-Setup.exe'
    checksum64     = 'ffabbad0805770067ead779e59ac0f7a85fcceb44dde5e4a5e5d29567047b29f'
    checksumType64 = 'sha256'
    softwareName   = 'DuckTape'
    silentArgs     = '/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey'
    validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
