if ($env:GITHUB_ACTIONS -ne "true" -or $env:RUNNER_ENVIRONMENT -ne "github-hosted") { throw "Only for disposable GitHub runners" }
# A fresh machine still shows Windows' and Edge's own first-start screens over everything.
foreach ($k in @(@('Windows\OOBE','DisablePrivacyExperience'), @('Edge','HideFirstRunExperience'))) { New-Item "HKLM:\SOFTWARE\Policies\Microsoft\$($k[0])" -Force | Out-Null; Set-ItemProperty "HKLM:\SOFTWARE\Policies\Microsoft\$($k[0])" $k[1] 1 -Type DWord }
foreach ($i in 1..8) { Stop-Process -Name msedge, chrome, firefox, Slashtype, WWAHost, UserOOBEBroker, CloudExperienceHostBroker, OneDrive, OneDriveSetup, wsl -Force -ErrorAction Ignore; Start-Sleep 1 }
$global:LASTEXITCODE = 0
