# Shared by the trials. They run only on throwaway machines, see .github/workflows/trial.yml.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'These trials change Windows in many places. They run only on throwaway machines.' }

$script:Problems = @()

# Windows 11 greets a new user with questions about privacy that cover everything. Nobody answers them here, so they are closed.
Get-Process WWAHost, UserOOBEBroker, WebExperienceHostApp -ErrorAction SilentlyContinue | ForEach-Object { "Closed: $($_.ProcessName)"; Stop-Process $_ -Force -ErrorAction SilentlyContinue }

function Check([bool]$good, [string]$what) {
    if ($good) { "ok       $what" } else { "PROBLEM  $what"; $script:Problems += $what }
}

function Tool([string]$folder) {
    & "out/$folder/avgstef-trial.exe" @args
    $script:Code = $LASTEXITCODE
}

# Runs a setup, but does not wait forever for a question that nobody answers.
function Setup([string]$file, [string]$name) {
    $run = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
    if ($run.WaitForExit(240000)) { "${name}: code $($run.ExitCode)" }
    else {
        "${name}: still running after four minutes"
        Get-Process | Where-Object MainWindowTitle | ForEach-Object { "Window: $($_.ProcessName): $($_.MainWindowTitle)" }
        Picture "$name hangs $env:RUNNER_ARCH"
    }
}

# Every avgstef that Windows lists under installed apps, for this user and for all users.
function Installed {
    Get-ItemProperty 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/*', 'HKLM:/Software/Microsoft/Windows/CurrentVersion/Uninstall/*' -ErrorAction SilentlyContinue |
        Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'avgstef*' }
}

function LogErrors([string]$since) {
    $lines = Get-ChildItem "$env:LOCALAPPDATA/avgstef/logs/*.log" -ErrorAction SilentlyContinue | Get-Content | Where-Object { $_ -match '"level":"(Error|Critical|Warning)"' }
    $lines | Group-Object { $_ -replace '"(timestamp|time)":"[^"]*"', '' } | Sort-Object Count -Descending | Select-Object -First 25 |
        ForEach-Object { "LOG x$($_.Count) " + $_.Group[0].Substring(0, [Math]::Min(700, $_.Group[0].Length)) }
    "Log: $(@($lines | Where-Object { $_ -match '"level":"(Error|Critical)"' }).Count) errors, $(@($lines).Count) with warnings"
}

function Picture([string]$name) {
    try {
        Add-Type -AssemblyName System.Drawing, System.Windows.Forms
        $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        $picture = New-Object Drawing.Bitmap $size.Width, $size.Height
        [Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
        $memory = New-Object IO.MemoryStream
        $picture.Save($memory, [Drawing.Imaging.ImageFormat]::Jpeg)
        "@@file $name.jpg"
        $text = [Convert]::ToBase64String($memory.ToArray())
        for ($i = 0; $i -lt $text.Length; $i += 8000) { '@@' + $text.Substring($i, [Math]::Min(8000, $text.Length - $i)) }
    } catch { "No picture ${name}: $_" }
}

function Finish {
    "RESULT   $($script:Problems.Count) problems"
    $script:Problems | ForEach-Object { "         $_" }
    if ($script:Problems.Count) { exit 1 }
}
