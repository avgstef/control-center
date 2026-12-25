<#
.SYNOPSIS
    Signs avgstef in the order of a release, with a certificate that only a throwaway build machine trusts, installs the
    result and checks every signature. It runs in .github/workflows/release.yml on branches.
#>
param([Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes the PC trust a test certificate. It runs only on throwaway build machines.' }

$certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=avgstef rehearsal' -CertStoreLocation Cert:\CurrentUser\My
Export-Certificate -Cert $certificate -FilePath rehearsal.cer | Out-Null
foreach ($store in 'Root', 'TrustedPublisher') { Import-Certificate rehearsal.cer -CertStoreLocation "Cert:\LocalMachine\$store" | Out-Null }

& $PSScriptRoot/publish.ps1 -Step Uninstaller
& $PSScriptRoot/signing.ps1 -Collect rehearsal -Version $Version
Get-ChildItem rehearsal | ForEach-Object { Set-AuthenticodeSignature -FilePath $_.FullName -Certificate $certificate -HashAlgorithm SHA256 | Out-Null }
& $PSScriptRoot/signing.ps1 -PutBack rehearsal -Version $Version
& $PSScriptRoot/publish.ps1 -Step Setup
if ($LASTEXITCODE) { throw 'The setup was not built.' }

$setup = Get-Item "artifacts/installer/avgstef-setup-$Version.exe"
$details = $setup.VersionInfo
if ("$($details.ProductName)".Trim() -ne 'Control Center by avgstef' -or "$($details.ProductVersion)".Trim() -ne $Version) { throw "The setup names '$($details.ProductName)' $($details.ProductVersion)." }
if ((Set-AuthenticodeSignature -FilePath $setup.FullName -Certificate $certificate -HashAlgorithm SHA256).Status -ne 'Valid') { throw 'The setup cannot be signed.' }

# Everything online is refused here, to see that the answers arrive.
Remove-Item "$env:LOCALAPPDATA/avgstef" -Recurse -Force -ErrorAction SilentlyContinue
Start-Process $setup.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=""' -Wait
$folder = "$env:ProgramFiles/avgstef"
foreach ($name in 'avgstef.exe', 'avgstef_native.dll', 'avgstef_video.dll', 'unins000.exe') {
    $status = (Get-AuthenticodeSignature "$folder/$name").Status
    "Installed ${name}: $status"
    if ($status -ne 'Valid') { throw "$name is not signed after the installation." }
}

$app = Start-Process "$folder/avgstef.exe" -PassThru
Start-Sleep 20
if ($app.HasExited) { throw 'The signed avgstef ended by itself.' }
$app.CloseMainWindow() | Out-Null
if (-not $app.WaitForExit(20000)) { $app.Kill() }
$settings = Get-Content "$env:LOCALAPPDATA/avgstef/settings.json" -Raw | ConvertFrom-Json
"First settings: pictures $($settings.ShowGameFootage), icons $($settings.DownloadAppIcons), new version $($settings.CheckForNewVersion), app updates every $($settings.UpdateCheckIntervalHours) hours"
if ($settings.ShowGameFootage -or $settings.DownloadAppIcons -or $settings.CheckForNewVersion -or $settings.UpdateCheckIntervalHours) { throw 'The answers of the setup did not arrive.' }

Start-Process "$folder/unins000.exe" -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
Start-Sleep 5
if ((Test-Path "$folder/avgstef.exe") -or (Test-Path HKLM:/Software/avgstef)) { throw 'The uninstaller left something behind.' }
'Rehearsal passed'
