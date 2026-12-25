# Troubleshooting

Start with the log: **Settings → Storage locations → Logs → Open**, or the **avgstef logs** quick action on the
dashboard. Logs are in `%LOCALAPPDATA%\avgstef\logs`. For more detail, set **Minimum log level** to *Debug*.

## Building

| Symptom | Cause and fix |
|---|---|
| `NETSDK1045: The current .NET SDK does not support targeting .NET 10.0` | Install the .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`. |
| `A compatible .NET SDK was not found` (global.json) | Same as above; `global.json` requires SDK 10.0.100 or newer. |
| `NU1101` / `NU1102` package not found | Check internet access to nuget.org, then `dotnet nuget locals all --clear` and restore again. |
| `NETSDK1100: To build a project targeting Windows on this operating system…` | You are building on Linux/macOS. The projects set `EnableWindowsTargeting`, so restore works, but WPF only runs on Windows. Build and run on Windows. |
| Publish error about missing `win-x64` assets | Use `scripts\publish.ps1`, which passes `-r win-x64` so restore includes the runtime. |

## Running

| Symptom | Cause and fix |
|---|---|
| "avgstef could not start" dialog | The message includes the reason and the log folder. The log has the full stack trace. |
| Notification "Settings were reset" | `settings.json` was not valid JSON. It was backed up as `settings.corrupt-*.json` next to the new file; compare or delete it. |
| Notification "Some settings were corrected" | A value was outside its allowed range (see [configuration.md](configuration.md)). It has been fixed and saved. |
| CPU shows *Measuring…* | Utilization needs two samples. It appears after one refresh interval. If it stays, `GetSystemTimes` is failing; set the log level to Debug to see the Win32 error. |
| Network shows *Measuring…* briefly after Wi-Fi/VPN changes | Intentional: when adapters change, one reading is skipped instead of showing a false spike. |
| Battery says *Unknown* | Windows did not report power status (common in some VMs). |
| Task Manager quick action reports "permission prompt was cancelled" | Task Manager asks for administrator rights on some systems; the UAC prompt was dismissed. |
| Icons or text look blurry on a second monitor | avgstef is Per-Monitor-V2 DPI aware. Check the display scaling in Windows Settings, then restart avgstef after moving between monitors with different scaling. |
| Fonts look different on Windows 10 | Windows 10 lacks *Segoe UI Variable*; avgstef falls back to *Segoe UI*. This is expected. |
| SmartScreen warning | The files are not signed yet. First [check the download](build-and-publish.md#install-users). If the fingerprint is right, choose *More info → Run anyway*. |

## Resetting avgstef

Close avgstef, then delete `%LOCALAPPDATA%\avgstef\settings.json`. Defaults are recreated on next start.
To remove everything, delete `%LOCALAPPDATA%\avgstef` and `%APPDATA%\avgstef`. Phase 1 has made no changes to Windows,
so there is nothing else to undo.

## Reporting a problem

Include the avgstef version (Settings → About), your Windows version and build (dashboard), and the relevant lines
from the log file. Logs contain your machine name and folder paths; review them before sharing.

## Phase 6–8 notes

- **"Windows protects this setting"** (Widgets and some taskbar options on recent Windows 11 builds): Windows blocks
  third-party changes to these values. avgstef changes nothing and tells you; use Windows Settings instead.
- **A taskbar change did not appear**: some options need Explorer to restart. Use the Restart Explorer banner, or sign
  out and back in.
- **Windows Update check fails or times out**: avgstef shows Windows Update's own reason (no internet, service turned
  off, busy installing). It never turns the service on or off for you.
- **GPU load says "Not reported"**: Windows provides GPU counters from WDDM 2.4 drivers onward. Update the graphics
  driver through Windows Update or the GPU maker.
- **Drive temperature or wear missing**: many drives only share these counters with administrators, and some never do.
- **Startup app for all users cannot be changed**: those entries are machine-wide; restart avgstef as administrator.
- **SF Pro not used**: avgstef uses SF Pro only if it is installed on the PC (Apple's licence prevents bundling it).
  Check Settings → Personalize → Font for the current state.
