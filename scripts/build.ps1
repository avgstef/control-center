<#
.SYNOPSIS
    Restores, builds and tests avgstef.

.DESCRIPTION
    Runs the standard verification pipeline for a phase:
      1. dotnet restore
      2. dotnet build (Release by default)
      3. unit tests
      4. integration tests (read-only against this PC; skip with -SkipIntegration)

    Stops at the first failure and returns a non-zero exit code.

    Everything is also written to artifacts\build.log. On failure the errors are listed and the window waits for
    a key press, so it does not close before you can read them (use -NoPause in automation).

.EXAMPLE
    .\scripts\build.ps1
    .\scripts\build.ps1 -Configuration Debug -SkipIntegration
    Or double-click build.cmd in the repository folder.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [switch] $SkipTests,
    [switch] $SkipIntegration,
    [switch] $NoPause
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'avgstef.sln'
$logDir = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'build.log'
"avgstef build $(Get-Date -Format s)" | Set-Content -Path $log -Encoding UTF8

function Stop-Build([int] $Code, [string] $Message) {
    Write-Host ""
    Write-Host $Message -ForegroundColor Red
    $errors = Select-String -Path $log -Pattern ': error |error CS|error MC|error NETSDK|error MSB|\[FAIL\]|Failed ' -SimpleMatch:$false |
        ForEach-Object { $_.Line.Trim() } | Select-Object -Unique -First 40
    if ($errors) {
        Write-Host ""
        Write-Host "Errors:" -ForegroundColor Yellow
        $errors | ForEach-Object { Write-Host "  $_" }
    }
    Write-Host ""
    Write-Host "Full output: $log" -ForegroundColor Yellow
    if (-not $NoPause) {
        Write-Host "Press any key to close..."
        [void][System.Console]::ReadKey($true)
    }
    exit $Code
}

function Invoke-Step([string] $Name, [scriptblock] $Action) {
    Write-Host ""
    Write-Host "==> $Name" -ForegroundColor Cyan
    "`n==> $Name" | Add-Content -Path $log -Encoding UTF8
    # Show output live and keep a copy in the log. Windows PowerShell turns stderr lines into errors under
    # 'Stop', so native output is collected with 'Continue' and the exit code decides success.
    $lines = New-Object System.Collections.Generic.List[string]
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Action 2>&1 | ForEach-Object {
            $line = "$_"
            Write-Host $line
            $lines.Add($line)
        }
    }
    finally {
        $ErrorActionPreference = $previous
        $lines | Add-Content -Path $log -Encoding UTF8
    }
    if ($LASTEXITCODE -ne 0) {
        Stop-Build $LASTEXITCODE "FAILED: $Name (exit code $LASTEXITCODE)"
    }
}

trap {
    "$_" | Add-Content -Path $log -Encoding UTF8
    Stop-Build 1 "The build script stopped: $_"
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Stop-Build 1 "The .NET SDK was not found. Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0"
}

"dotnet --list-sdks:" | Add-Content -Path $log -Encoding UTF8
dotnet --list-sdks 2>&1 | Add-Content -Path $log -Encoding UTF8

Invoke-Step 'Restore' { dotnet restore $solution }
Invoke-Step "Build ($Configuration)" { dotnet build $solution --configuration $Configuration --no-restore }

if (-not $SkipTests) {
    Invoke-Step 'Unit tests' {
        dotnet test (Join-Path $root 'tests\avgstef.UnitTests\avgstef.UnitTests.csproj') --configuration $Configuration --no-build
    }
    if (-not $SkipIntegration) {
        Invoke-Step 'Integration tests (read-only)' {
            dotnet test (Join-Path $root 'tests\avgstef.IntegrationTests\avgstef.IntegrationTests.csproj') --configuration $Configuration --no-build
        }
    }
}

$exe = Join-Path $root "src\avgstef.App\bin\$Configuration\net10.0-windows\avgstef.exe"
Write-Host ""
Write-Host "Build succeeded." -ForegroundColor Green
Write-Host "Run avgstef: $exe"
if (-not $NoPause -and $Host.Name -eq 'ConsoleHost' -and [Environment]::GetCommandLineArgs() -match '-File|-Command') {
    Write-Host "Press any key to close..."
    [void][System.Console]::ReadKey($true)
}
