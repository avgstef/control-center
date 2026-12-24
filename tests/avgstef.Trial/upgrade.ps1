# Installs the last public version, uses it, installs the new one over it, and takes everything back.
. "$PSScriptRoot/shared.ps1"
$ProgressPreference = 'SilentlyContinue'
$silent = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'

if ($env:RUNNER_ARCH -eq 'ARM64') {
    # Windows on ARM takes the setup of the last public version for AVG Antivirus and refuses it, so only the new one is tried here.
    Setup (Get-ChildItem out/avgstef-setup-*.exe).FullName 'New setup'
    for ($i = 0; $i -lt 60 -and -not @(Installed).Count; $i++) { Start-Sleep 2 }
    $exe = "$env:ProgramFiles/avgstef/avgstef.exe"
    Check (@(Installed).Count -eq 1 -and (Test-Path $exe)) 'the new version is installed'
    if (-not (Test-Path $exe)) { Picture "new setup did nothing $env:RUNNER_ARCH"; Finish }
    $app = Start-Process $exe -PassThru
    Start-Sleep 60
    Check (-not $app.HasExited) 'the new version runs'
    Picture "new version $env:RUNNER_ARCH"
    $app.CloseMainWindow() | Out-Null
    if (-not $app.WaitForExit(30000)) { $app.Kill() }
    Start-Process "$env:ProgramFiles/avgstef/unins000.exe" -ArgumentList $silent -Wait
    Start-Sleep 10
    Check (@(Installed).Count -eq 0 -and -not (Test-Path $exe)) 'uninstalled'
    LogErrors
    Finish
    return
}

Tool old places old-places.txt
Tool trial snapshot before.txt old-places.txt

Invoke-WebRequest https://github.com/avgstef/control-center/releases/download/Release1.0/avgstef-cc-installer.exe -OutFile old-setup.exe -UseBasicParsing
Setup ./old-setup.exe 'Old setup'
$old = @(Installed)
$old | ForEach-Object { "Old: $($_.DisplayName) $($_.DisplayVersion) in $($_.InstallLocation)" }
Check ($old.Count -eq 1) 'the last public version is installed'
$oldExe = Join-Path $old[0].InstallLocation 'avgstef.exe'

$app = Start-Process $oldExe -PassThru
Start-Sleep 25
Check (-not $app.HasExited) 'the last public version runs'
Picture "upgrade 1 old $env:RUNNER_ARCH"
$app.CloseMainWindow() | Out-Null
if (-not $app.WaitForExit(20000)) { $app.Kill() }

# What a user would have chosen and collected in the old version.
$settingsFile = "$env:LOCALAPPDATA/avgstef/settings.json"
$settings = Get-Content $settingsFile -Raw | ConvertFrom-Json
"Old settings: schema $($settings.SchemaVersion)"
$settings.LogRetentionDays = 30
$settings.DownloadAppIcons = $false
$settings.MonitoringRefreshSeconds = 5
$settings.CreateRestorePointBeforeChanges = $false
$settings | ConvertTo-Json -Depth 9 | Set-Content $settingsFile -Encoding utf8
$gamingFile = "$env:LOCALAPPDATA/avgstef/gaming.json"
@{ BoostEnabled = $true; PowerPlan = 'KeepCurrent'; AppsToClose = @('some-app'); CustomGames = @(@{ Name = 'My old game'; ExecutablePath = 'C:\Windows\System32\charmap.exe' }) } |
    ConvertTo-Json -Depth 9 | Set-Content $gamingFile -Encoding utf8
Tool old apply-all

$app = Start-Process $oldExe -PassThru
Start-Sleep 15
$app.CloseMainWindow() | Out-Null
if (-not $app.WaitForExit(20000)) { $app.Kill() }

Setup (Get-ChildItem out/avgstef-setup-*.exe).FullName 'New setup'
for ($i = 0; $i -lt 30 -and -not (Test-Path "$env:ProgramFiles/avgstef/avgstef.exe"); $i++) { Start-Sleep 2 }
$new = @(Installed)
$new | ForEach-Object { "Now: $($_.DisplayName) $($_.DisplayVersion) in $($_.InstallLocation)" }
Check ($new.Count -eq 1) "one avgstef is listed ($($new.Count))"
Check (-not (Test-Path $oldExe) -or $oldExe -like "$env:ProgramFiles*") 'the old program is gone'
$exe = "$env:ProgramFiles/avgstef/avgstef.exe"
Check (Test-Path $exe) 'the new program is in Program Files'
$links = @(Get-ChildItem "$env:APPDATA/Microsoft/Windows/Start Menu", "$env:ProgramData/Microsoft/Windows/Start Menu" -Recurse -Filter 'avgstef*.lnk' -ErrorAction SilentlyContinue)
Check ($links.Count -eq 1) "one entry in the Start menu ($($links.Count))"

$app = Start-Process $exe -PassThru
Start-Sleep 30
Check (-not $app.HasExited) 'the new version runs on the old settings'
Picture "upgrade 2 new $env:RUNNER_ARCH"
$app.CloseMainWindow() | Out-Null
$closed = $app.WaitForExit(20000)
Check $closed 'the new version closes when asked'
if (-not $closed) { $app.Kill() }

$settings = Get-Content $settingsFile -Raw | ConvertFrom-Json
"New settings: schema $($settings.SchemaVersion)"
Check ($settings.LogRetentionDays -eq 30 -and $settings.DownloadAppIcons -eq $false -and $settings.MonitoringRefreshSeconds -eq 5 -and $settings.CreateRestorePointBeforeChanges -eq $false) 'the chosen settings are still there'
$gaming = Get-Content $gamingFile -Raw | ConvertFrom-Json
Check ($gaming.BoostEnabled -and $gaming.CustomGames[0].Name -eq 'My old game' -and $gaming.AppsToClose[0] -eq 'some-app') 'the games and Game Boost choices are still there'
Check (@(Get-ChildItem "$env:LOCALAPPDATA/avgstef" -Filter '*corrupt*').Count -eq 0) 'no settings file was thrown away as damaged'

# The new version must be able to take back what the old one changed.
$has = Start-Process $exe -ArgumentList '--undo-everything', 'check' -PassThru -Wait
Check ($has.ExitCode -eq 1) "the new version sees the tweaks of the old one, code $($has.ExitCode)"
$undo = Start-Process $exe -ArgumentList '--undo-everything' -PassThru -Wait
Check ($undo.ExitCode -eq 0) "undo everything from the old version, code $($undo.ExitCode)"
if ($undo.ExitCode -ne 0) { Tool trial left }
Tool trial snapshot after.txt old-places.txt
Tool trial compare before.txt after.txt
Check ($script:Code -eq 0) 'Windows is as before the old version'

LogErrors
Start-Process "$env:ProgramFiles/avgstef/unins000.exe" -ArgumentList $silent -Wait
Start-Sleep 5
Check (@(Installed).Count -eq 0 -and -not (Test-Path $exe)) 'uninstalled'
Check (Test-Path $settingsFile) 'a silent uninstall keeps the settings'
Finish
