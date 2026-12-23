$ErrorActionPreference = 'Stop'

# The installer refuses an older Windows with a bare exit code; say why instead.
if ([Environment]::OSVersion.Version.Build -lt 18362) {
  throw 'Slashtype needs Windows 10 version 1903 (build 18362) or later, or Windows Server 2022 or later.'
}

$packageArgs = @{
  packageName    = $env:ChocolateyPackageName
  fileType       = 'exe'
  url            = 'https://github.com/founden-bot/slashtype-windows/releases/download/v0.0.0/Slashtype-Setup-0.0.0.exe'
  checksum       = 'CHECKSUM'
  checksumType   = 'sha256'
  silentArgs     = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
  validExitCodes = @(0)
}

Install-ChocolateyPackage @packageArgs
