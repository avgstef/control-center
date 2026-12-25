<#
.SYNOPSIS
    Publishes avgstef as a self-contained Windows x64 program, optionally signs it and builds the installer.

.DESCRIPTION
    Output: artifacts\publish\win-x64\avgstef.exe and a few libraries, which must stay beside it.
    They are not packed into avgstef.exe, because then they would be unpacked where other programs can swap them.
    The result runs on Windows 10 (build 19041+) and Windows 11 x64 without installing .NET.

.PARAMETER Installer
    Also builds artifacts\installer\avgstef-setup-<version>.exe with Inno Setup 6 (ISCC.exe must be installed).

.PARAMETER CertificateThumbprint
    Signs avgstef.exe (and the installer) with the code-signing certificate that has this thumbprint in your
    certificate store, using signtool.exe from the Windows SDK. Without it nothing is signed.

.PARAMETER Step
    All (normal) does everything. A signing service that works between the steps needs them one at a time:
    Program publishes and stops. Uninstaller writes the uninstaller that has to be signed to artifacts\uninstaller.
    Setup builds the setup from the files that are there now, with the signed uninstaller when there is one.

.PARAMETER TimestampUrl
    RFC 3161 timestamp server used when signing.

.EXAMPLE
    .\scripts\publish.ps1 -Installer
    .\scripts\publish.ps1 -Installer -CertificateThumbprint 0123456789ABCDEF...
#>
[CmdletBinding()]
param(
    [switch]$Installer,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [ValidateSet('All', 'Program', 'Uninstaller', 'Setup')]
    [string]$Step = 'All'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\avgstef.App\avgstef.App.csproj'

function Find-Tool([string]$name, [string[]]$candidates) {
    $command = Get-Command $name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($pattern in $candidates) {
        $found = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}

function Sign-File([string]$path) {
    if (-not $CertificateThumbprint) { return }
    $signtool = Find-Tool 'signtool.exe' @("${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe")
    if (-not $signtool) {
        Write-Host 'signtool.exe was not found (install the Windows SDK). The file was NOT signed.' -ForegroundColor Yellow
        return
    }
    & $signtool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $path
    if ($LASTEXITCODE -ne 0) { throw "Signing $path failed (exit code $LASTEXITCODE)." }
    & $signtool verify /pa $path
    if ($LASTEXITCODE -ne 0) { throw "The signature on $path did not verify." }
    Write-Host "Signed and verified $path" -ForegroundColor Green
}

$uninstaller = Join-Path $root 'artifacts\uninstaller'
if ($Step -in 'All', 'Program') {
    # The runtime identifier is passed explicitly as well, so restore produces win-x64 assets.
    # Every own file names the same product version, without the commit that the SDK would add.
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishProfile=win-x64 -p:IncludeSourceRevisionInInformationalVersion=false
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Publish failed (exit code $LASTEXITCODE)." -ForegroundColor Red
        exit $LASTEXITCODE
    }

    Remove-Item $uninstaller -Recurse -Force -ErrorAction SilentlyContinue
}

$exe = Join-Path $root 'artifacts\publish\win-x64\avgstef.exe'
if (-not (Test-Path $exe)) {
    Write-Host "Publish reported success but $exe was not found." -ForegroundColor Red
    exit 1
}

$sizeMb = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Published $exe ($sizeMb MB)" -ForegroundColor Green

if (-not (Get-ChildItem (Split-Path $exe) -Filter 'avgstef_native.dll')) {
    throw 'The libraries are missing beside avgstef.exe. Unpacked libraries are not safe, see win-x64.pubxml.'
}

if ($Step -in 'All', 'Program') {
    Sign-File $exe
    Get-ChildItem (Split-Path $exe) -Filter 'avgstef_*.dll' | ForEach-Object { Sign-File $_.FullName }
}

if ($Installer -or $Step -in 'Uninstaller', 'Setup') {
    $iscc = Find-Tool 'ISCC.exe' @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
    if (-not $iscc) {
        Write-Host 'Inno Setup 6 (ISCC.exe) was not found. Install it from jrsoftware.org or with: winget install JRSoftware.InnoSetup' -ForegroundColor Red
        exit 1
    }

    $version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''
    $arguments = @("/DAppVersion=$version", (Join-Path $root 'installer\avgstef.iss'))
    if ($Step -eq 'Uninstaller' -or ($Step -eq 'All' -and $CertificateThumbprint)) {
        # Inno Setup writes the uninstaller, says that it has to be signed, and stops. That stop is expected.
        New-Item $uninstaller -ItemType Directory -Force | Out-Null
        & $iscc '/Q' "/DSignedUninstallerDir=$uninstaller" @arguments 2>&1 | ForEach-Object { "$_" }
        $file = Get-ChildItem $uninstaller -File
        if (@($file).Count -ne 1) { throw 'Inno Setup did not write the uninstaller that has to be signed.' }
        Write-Host "Uninstaller to sign: $($file.FullName)" -ForegroundColor Green
        if ($Step -eq 'Uninstaller') { exit 0 }
        Sign-File $file.FullName
    }

    if ((Test-Path $uninstaller) -and (Get-ChildItem $uninstaller -File)) { $arguments = @("/DSignedUninstallerDir=$uninstaller") + $arguments }
    & $iscc @arguments
    if ($LASTEXITCODE -ne 0) { throw "Building the installer failed (exit code $LASTEXITCODE)." }

    $setup = Get-ChildItem (Join-Path $root 'artifacts\installer') -Filter 'avgstef-setup-*.exe' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    Write-Host "Built installer $($setup.FullName)" -ForegroundColor Green
    Sign-File $setup.FullName
}
