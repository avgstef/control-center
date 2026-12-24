# Runs avgstef for a long time: "walk" opens every page again and again, "rest" leaves it in the notification area with the
# overlay and all widgets, "play" starts and ends a game and sometimes ends avgstef hard in the middle.
param([string]$kind, [string]$minutes)
. "$PSScriptRoot/shared.ps1"
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "Resolution stays: $_" }
Tool trial $kind (Resolve-Path out/app/avgstef.exe).Path $minutes
Check ($script:Code -eq 0) "$kind for $minutes minutes, code $script:Code"
Picture "$kind end $env:RUNNER_ARCH"
LogErrors
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error', 'Application Hang' } -ErrorAction SilentlyContinue |
    Where-Object Message -match 'avgstef' | Select-Object -First 5 | ForEach-Object { "EVENT $($_.TimeCreated) $($_.Message.Substring(0, [Math]::Min(900, $_.Message.Length)))" }
Finish
