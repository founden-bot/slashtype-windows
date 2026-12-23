# The Store package: out\Slashtype-<version>.msix, unsigned (Microsoft signs it), and with -Test one signed for this machine only.
param([string]$Version, [string]$Identity, [string]$Publisher, [string]$Title)
$ErrorActionPreference = 'Stop'
$kit = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.*\x64\makeappx.exe' | Sort-Object FullName | Select-Object -Last 1 | Split-Path
$dir = 'out\msix'; Remove-Item $dir -Recurse -Force -ErrorAction Ignore; New-Item $dir -ItemType Directory | Out-Null
Copy-Item out\app\* $dir -Recurse
Copy-Item out\app\Slashtype.exe "$dir\SlashtypeStartup.exe"
if (Test-Path out\app\Slashtype.exe.config) { Copy-Item out\app\Slashtype.exe.config "$dir\SlashtypeStartup.exe.config" }
Copy-Item store\images $dir -Recurse
(Get-Content store\AppxManifest.xml -Raw).Replace('__IDENTITY__', $Identity).Replace('__PUBLISHER__', $Publisher).Replace('__VERSION__', $Version).Replace('__TITLE__', $Title) | Set-Content "$dir\AppxManifest.xml" -Encoding utf8
Push-Location $dir
& "$kit\makepri.exe" createconfig /cf ..\priconfig.xml /dq en-US /o | Out-Null
& "$kit\makepri.exe" new /pr . /cf ..\priconfig.xml /of resources.pri /o | Select-Object -Last 3
Pop-Location
& "$kit\makeappx.exe" pack /d $dir /p "out\Slashtype-$Version.msix" /o | Select-Object -Last 2
if ($LASTEXITCODE) { exit 1 }
$cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName test -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Copy-Item "out\Slashtype-$Version.msix" out\test.msix
$pw = ConvertTo-SecureString 'only-for-this-runner' -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath out\test.pfx -Password $pw | Out-Null
Export-Certificate -Cert $cert -FilePath out\test.cer | Out-Null
& "$kit\signtool.exe" sign /fd SHA256 /f out\test.pfx /p only-for-this-runner out\test.msix | Select-Object -Last 1
Remove-Item out\test.pfx
