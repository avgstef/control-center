@echo off
rem Double-click to build and test avgstef. The window stays open so you can read the result.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" -NoPause %*
echo.
pause
