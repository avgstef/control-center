<#
.SYNOPSIS
    Hands avgstef's own files to a signing service and takes them back. Used by .github/workflows/release.yml.

.PARAMETER Collect
    Copies the program, avgstef's own libraries and the uninstaller into this folder. Nothing from others is among them.

.PARAMETER PutBack
    Takes the signed files from this folder, checks every signature, and puts them where the setup is built from.

.PARAMETER Version
    The version that each file has to name.
#>
[CmdletBinding()]
param([string]$Collect, [string]$PutBack, [Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$uninstaller = (Get-ChildItem (Join-Path $root 'artifacts\uninstaller') -File | Select-Object -First 1).FullName
if (-not $uninstaller) { throw 'Run publish.ps1 -Step Uninstaller first.' }
$files = [ordered]@{ 'uninstaller.exe' = $uninstaller }
foreach ($name in 'avgstef.exe', 'avgstef_native.dll', 'avgstef_video.dll') { $files[$name] = Join-Path $root "artifacts\publish\win-x64\$name" }

if ($Collect) { New-Item $Collect -ItemType Directory -Force | Out-Null }
foreach ($name in $files.Keys) {
    if ($Collect) {
        Copy-Item $files[$name] (Join-Path $Collect $name)
        $details = (Get-Item (Join-Path $Collect $name)).VersionInfo
        if ("$($details.ProductName)".Trim() -ne 'Control Center by avgstef' -or "$($details.ProductVersion)".Trim() -ne $Version) {
            throw "$name names '$($details.ProductName)' $($details.ProductVersion), not 'Control Center by avgstef' $Version."
        }
        "To sign: $name"
    }
    else {
        $signed = Join-Path $PutBack $name
        $signature = Get-AuthenticodeSignature $signed
        if ($signature.Status -ne 'Valid') { throw "$name came back with the signature status $($signature.Status)." }
        Copy-Item $signed $files[$name] -Force
        "Signed by $($signature.SignerCertificate.Subject): $name"
    }
}
