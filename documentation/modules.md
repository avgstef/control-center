# Modules

Every module is declared in `src/avgstef.Modules/ModuleCatalog.cs`. A module is either **Available** (implemented
in this build) or **Planned** (its page says so, lists the planned capabilities and offers no actions).

| Module | Id | Phase | Status in this build |
|---|---|---|---|
| Home | `home` | 1 | **Available** |
| Overview | `dashboard` | 1 | **Available** |
| Settings | `settings` | 1 | **Available** |
| Hardware Monitor | `monitoring` | 2 (advanced in 7) | **Available** |
| Software Manager | `software` | 3 | **Available** |
| Optimization | `optimization` | 4 | **Available** |
| Debloating | `debloat` | 4 | **Available** |
| Recovery | `recovery` | 5 | **Available** |
| Personalization | `personalization` | 6 | **Available** |
| Drivers | `drivers` | 7 | **Available** |
| Update Center | `updates` | 7 | **Available** |
| Maintenance | `maintenance` | 8 | **Available** |

## Dashboard

Shows live, measured information only.

| Card | Source | Notes |
|---|---|---|
| Hero: machine name, Windows product, version, build, architecture | Registry `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion`, `RuntimeInformation` | Product name corrected to "Windows 11" when build ≥ 22000 |
| System status | `HealthEvaluator` over memory and drive readings | Flags memory ≥ 90 % and drives with < 10 % free space; nothing else is claimed |
| Processor | Registry `ProcessorNameString`, `Environment.ProcessorCount`, `GetSystemTimes` | Utilization needs two samples; first reading shows *Measuring…* |
| Memory | `GlobalMemoryStatusEx` | Physical memory |
| Network | `NetworkInterface.GetIPStatistics` over adapters that are up (excluding loopback and tunnels) | A reading is skipped when adapters connect/disconnect, to avoid false spikes |
| Storage | `DriveInfo` (fixed, ready drives) | Refresh button re-reads drives |
| Power & session | `GetSystemPowerStatus`, `Environment.TickCount64`, `WindowsPrincipal` | Distinguishes "no battery" from "unknown" |
| Quick actions | Shell execute of `ms-settings:`, `taskmgr.exe`, `devmgmt.msc`, `cleanmgr.exe`, log folder | Only opens Windows' own tools; failures (including a cancelled UAC prompt) are reported |
| Recent activity | `IActivityLog` (in memory, also logged) | Persistent history arrives with SQLite |
| Not measured yet | Static list | GPU, temperatures, drivers, pending updates, startup apps, with their phases |

Live readings refresh every 1/2/5/10 seconds (Settings). Histories keep the last 60 readings.

## Hardware Monitor

Read-only inventory, collected once per session in the background (WMI is slow) and cached; **Refresh** re-reads it.

| Section | Source | Notes |
|---|---|---|
| Processor | `Win32_Processor` | Cores/threads, max clock, L2/L3; live usage graph shared with the dashboard |
| Memory | `Win32_PhysicalMemory` + live readings | Slot, size, configured speed, manufacturer, part number |
| Graphics | `Win32_VideoController`, display class registry key | VRAM from `HardwareInformation.qwMemorySize`; if only WMI's 32-bit field is available the value is marked "may be capped at 4 GB" |
| Physical disks | `MSFT_PhysicalDisk` (`root\Microsoft\Windows\Storage`) | Media type, interface, size, Windows-reported health |
| System | `Win32_ComputerSystem`, `Win32_BIOS`, `Win32_OperatingSystem` | Firmware placeholders like "To Be Filled By O.E.M." are shown as *Not reported* |
| Temperatures & fans | — | Not available: needs a kernel driver; evaluated in Phase 7 |

If a section cannot be read, it stays empty and a warning explains why; the rest still loads.

## Software Manager

Uses WinGet (part of Microsoft's App Installer). If WinGet is missing, the page says so and links to App Installer in the Store.

| Tab | What it does |
|---|---|
| Discover | `winget search`; select one or more results and install. |
| Installed | `winget list`, filterable. Entries without a source are local software WinGet recognises; they can be uninstalled through their own uninstaller. |
| Updates | `winget upgrade` list; select and update. |
| Queue & history | Operations run one at a time with live WinGet output and a Cancel button; finished operations are stored in SQLite. |

Rules:

- Every install, update and uninstall shows an in-app confirmation first; uninstall is marked as destructive.
- Commands are run without a shell, each argument passed separately: `winget install --id <id> --exact --silent --accept-package-agreements --source <source> --accept-source-agreements --disable-interactivity`.
- avgstef never elevates; installers that need administrator rights trigger Windows' own UAC prompt.
- After WinGet finishes, the result is checked independently (`winget list --id` for install/uninstall, the update list for updates).
  Outcome is **Succeeded** only if that check agrees; **Not verified** if the check could not run; **Failed** otherwise.
- Cancelling stops WinGet; an installer that already started may finish or roll back on its own, and the message says so.
- Collections, import/export, custom and portable apps and profile recommendations come later (with profiles).

## Optimization

16 tweaks in `src/avgstef.Modules/Optimization/TweakCatalog.cs`, each a documented registry setting with its Windows default.

| Level | Tweaks |
|---|---|
| Safe | Show file extensions · Turn off advertising ID · Remove web results from Start search · Turn off tips · Hide suggestions in Settings · Turn off Start app suggestions · Turn off lock screen tips |
| Balanced | Faster menus · No startup app delay · Turn off background game recording · Turn off transparency · Full right-click menu (Windows 11) · Turn off Fast Startup (admin) |
| Aggressive | Turn off mouse acceleration · Turn off window animations · Limit diagnostic data to required (admin) |

Flow for each tweak: read current values → save originals (kept from the first apply) → write → read back → report.
A failure part-way restores what was written; a value that does not stick (policy) is reported and restored.
Undo writes the saved originals back (or deletes values and keys that did not exist) and verifies them.
Machine-wide tweaks are disabled unless avgstef runs as administrator; "Restart as administrator" asks Windows (UAC) explicitly.
Never touched: Defender, Firewall, Windows Update, UAC.

## Debloating

Lists Store apps for the current user (`Get-AppxPackage` through Windows PowerShell), with:

- **Recommended** apps by preset (Minimal → Balanced → Aggressive) from `BloatCatalog.cs`, each with a note.
- **Other removable apps**, selectable with a warning.
- **Protected** apps that cannot be selected: Microsoft Store, Windows Security, App Installer (WinGet), Xbox sign-in,
  shell components, runtimes, frameworks, packages Windows marks non-removable, and anything another app depends on.

Removal uses `Remove-AppxPackage` for the current user, is verified, and is recorded. **Restore** re-registers the app
from its manifest when its files are still on the PC; otherwise avgstef says to reinstall it from the Microsoft Store.

## Recovery

| Feature | How | Needs admin |
|---|---|---|
| Restore points | WMI `SystemRestore.CreateRestorePoint`, then re-read to confirm a new point exists. Windows allows one every 24 h by default; a skipped point is reported as skipped. Restoring opens Windows' System Restore. | Yes |
| Restore point before changes | Optional (Settings → Privacy & safety), before applying tweaks or removing apps. Result is shown with the outcome. | Yes |
| Registry backup | `reg export` of every existing key avgstef's tweaks use; restore with `reg import` (adds values back, does not delete newer ones). | Only for HKLM on restore |
| Driver backup | `pnputil /export-driver *`; restore with `pnputil /add-driver *.inf /subdirs /install`. | Yes |
| Configuration snapshot | JSON with avgstef settings, applied tweak ids and removed apps. Restore shows a plan first, then applies/undoes tweaks through the tweak engine (verified) and restores settings. Tweaks set outside avgstef are reported, not forced. | No |

Backups live in `%APPDATA%\avgstef\backups` and can be shown or deleted from the page (deletion is limited to that folder).

## Personalization (Phase 6)

- **Options** (`WindowsOptionCatalog`): 20 per-user (HKCU) Windows settings in five groups: Theme (app mode, Windows mode,
  accent on Start/taskbar, accent on title bars), Taskbar (alignment, search, Task view, Widgets, combine buttons,
  seconds), Start (layout, recent files), File Explorer (open to, hidden files, compact view, check boxes) and Desktop
  icons. Options newer than the running Windows build are hidden. Nothing machine-wide; transparency and file
  extensions stay in Optimization so a value is never managed twice.
- **Applying** (`PersonalizationService`): each choice is written, read back and, if Windows refused or ignored it, put
  back and reported. The state before every change is saved, so **Undo last change** restores it. Windows is notified
  (`WM_SETTINGCHANGE`) so most changes appear immediately; ones that need Explorer show a Restart Explorer banner.
- **Wallpaper**: shows the current one; a new one must be an existing local JPG/PNG/BMP.
- **Profiles**: built-in looks (Windows defaults, Night mode, Focused, Classic, Power user), save your current look,
  export to `*.avgstef-profile.json`, import. Applying a profile always shows the exact list of changes first.
  Imported files are size-limited, must carry the avgstef format marker and schema version, and only known option
  and choice ids are kept; everything else is reported and ignored. Profiles cannot contain commands.

## Drivers (Phase 7)

- Lists every driver (`Win32_PnPSignedDriver`): device, class, provider, version, date, signature, INF, hardware and
  instance IDs. Search, class filters, a third-party filter, and a details pane with copy.
- **Problem devices** (`Win32_PnPEntity`, error code ≠ 0) with plain-language explanations of Device Manager codes.
- **Driver updates** come only from Windows Update (the official channel for manufacturers' drivers); avgstef lists
  them and opens Optional updates to install. It never downloads drivers itself and never touches firmware or BIOS.
- **Back up drivers** (administrator) through `pnputil /export-driver`; restore lives in Recovery.

## Update Center (Phase 7)

- **Apps**: WinGet updates with select, *Update selected*, *Update all* (except pinned), and per-app **pinning**.
  Updates run through the Software Manager's verified queue.
- **Windows**: pending updates from the Windows Update Agent (read-only), with security and driver updates marked,
  a pending-restart notice, and update history. Installing is left to Windows Update; avgstef never hides, blocks or
  installs Windows updates and never restarts the PC.
- **Schedule**: check every 6 h / 12 h / day / week or off, optionally including Windows Update. App updates can be
  installed automatically inside a maintenance window (only while avgstef is open, on mains power, never pinned apps).

## Maintenance (Phase 8)

- **Cleanup** (`CleanupService` + `CleanupRules`): your Temp folder and the Windows Temp folder (older than a day),
  thumbnail cache, DirectX shader cache, app crash dumps, Windows error reports, Edge/Chrome/Firefox caches (only while
  that browser is closed), and the Recycle Bin (never pre-selected). A scan shows sizes first; cleaning deletes only
  scanned files that still exist, are still old enough and still inside the rule's folder; links are never followed;
  locked files are skipped; freed space is counted per file actually removed. No registry cleaning, no system files,
  no Downloads or documents.
- **Startup apps**: Run keys and Startup folders, turned on/off through the same StartupApproved flags Task Manager
  uses (nothing is deleted). Machine-wide entries need administrator rights.
- **Large files**: the 50 biggest files ≥ 100 MB in a folder you choose; show in folder or move to the Recycle Bin.
- **Storage**: drives with usage, plus Storage Sense and Disk Cleanup for Windows' own system cleanup.
- **Reminders**: optional weekly/monthly reminder; avgstef never cleans on its own.

## Alerts (Phase 7)

`AlertService` raises a notification when CPU or memory stays above its threshold for 60 seconds, or a drive's free
space drops below its threshold (checked every 10 minutes). Each alert has a cooldown. Configure in Settings.

## Settings

| Setting | Values | Effect |
|---|---|---|
| Accent color | Neon orange, Electric cyan | Applied immediately after saving |
| Animations | On/Off | Page transitions |
| Monitoring refresh rate | 1, 2, 5, 10 s | Live sampling interval |
| Informational notifications | On/Off | Warnings and errors are always shown |
| Minimum log level | Debug, Information, Warning, Error | Applied immediately after saving |
| Log retention | 7, 14, 30, 90 days | Old logs are removed at startup |

Edits are held in the form until **Save changes**; **Revert** discards them; **Restore defaults** fills the form
with defaults but does not save. Storage locations can be opened in Explorer. Settings that belong to later
phases (startup behavior, update preferences, maintenance scheduling, data location, import/export, privacy)
are listed as planned instead of being shown as controls that do nothing.

## Shell

- **Home hub:** the start screen. A central "device" shows live CPU, memory and system-drive usage; side cards show a
  live CPU graph, the graphics adapter and uptime. Every module (except Settings) is a bubble on an arc above it,
  linked by a flowing dotted connector; planned modules are dimmed and show their phase. Bubbles enter one by one
  and magnify on hover.
- **Floating dock:** at the bottom of every page except Home; icon per module, magnifies on hover, glowing pill and
  dot for the current page. Replaces the old sidebar.
- **Top bar:** logo (returns Home), breadcrumb, search, live CPU/RAM, notifications, settings.
- **Global search:** `Ctrl+K` focuses it. Matches module titles, descriptions and keywords. `Enter` opens the first
  match, `Esc` clears.
- **Motion:** page transitions (fade, lift, scale), staggered entrance of cards, hover scaling. All motion follows
  Settings → Animations. Connector animation runs at 24 fps and only while Home is visible.
- **Notification center:** bell with unread badge; dismiss individually or clear all.
- **Window chrome:** custom caption buttons, drag, double-click to maximize, Windows 11 rounded corners.

## 1.0 polish
- **Optimization:** 105 tweaks (53 standard, 52 expert) in 17 categories, with Power Saver, Balanced, Gaming and Extreme Performance presets. See `optimization-catalog.md` for every tweak, plus what was left out and why.
- **Debloat:** the real app logo and name from each package manifest, search, and click anywhere on a row to select it.
- **Drivers:** the whole page scrolls, the driver list has a fixed height, and the details pane scrolls.
- **Everywhere:** smooth scrolling runs once per display frame, so it follows the monitor's refresh rate (240 Hz and above). It turns off when animations are turned off.
- **Home:** the processor card shows the CPU model, cores, threads and clock speed.

## 1.1: Apps & Updates and Gaming
- **Apps & Updates** (`software`) merges Software Manager and Update Center. The former Update Center is its Updates tab. The old `updates` id still works: navigating to it opens that tab (`IPageWithSections`).
- **Gaming** (`gaming`) holds the library, per-game settings, Game Boost, display check, network, controller and input tester, gaming tweaks, cleanup and session reports. See `gaming.md`.
