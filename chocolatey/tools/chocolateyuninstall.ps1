$ErrorActionPreference = 'Stop'

# Slashtype's own uninstaller, which also stops the app.
$key = Get-UninstallRegistryKey -SoftwareName 'Slashtype*' | Select-Object -First 1
if ($key) {
  $file = "$($key.UninstallString)".Trim('"')
  Uninstall-ChocolateyPackage -PackageName $env:ChocolateyPackageName -FileType 'exe' -SilentArgs '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -File $file -ValidExitCodes @(0)
}
