# Gaming

The Gaming page has eight tabs. Nothing on it changes your PC until you press a button, except Game Boost while a game runs.

## Library
**Where games come from.** Each launcher is read from its own files and never changed:

| Launcher | What avgstef reads |
|---|---|
| Steam | `libraryfolders.vdf` and each `appmanifest_*.acf`. Covers come from `appcache\librarycache`. |
| Epic Games | `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item`. DLC and non-game items are skipped. |
| GOG | `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games`. |
| Xbox / Game Pass | The `.GamingRoot` folders on every drive (or `XboxGames`), and each game's `Content\MicrosoftGame.config`. DTDs are refused. |
| Ubisoft Connect | `HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs`. |
| Battle.net, EA app, Riot | Windows' list of installed programs, filtered by publisher. |
| Added by you | The program you choose. |

**Main program.** When a launcher does not name the game's main program, avgstef picks one:
- It skips installers, redistributables, crash reporters and anti-cheat.
- It prefers names that match the game, and Unreal "Shipping" builds.
- If it picks wrong, use **Change program**.

**Play buttons.** These use the launcher's own link (`steam://`, `com.epicgames.launcher://`, `uplay://`, `msxbox://`). Only these schemes are accepted.

## Per-game Windows settings
| Option | Where Windows keeps it |
|---|---|
| Graphics card | `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, value `GpuPreference` |
| Fullscreen optimizations, DPI override | `HKCU\...\AppCompatFlags\Layers`. Other compatibility flags are kept. |
| CPU priority | `HKLM\...\Image File Execution Options\<name>.exe\PerfOptions\CpuPriorityClass`. Needs administrator rights, and applies to every program with that file name. |

**Windows defaults** removes these entries.

## Game Boost
**Detection.** A game is detected when a program inside its install folder runs. Games you added match on their exact program. Helper programs (crash handlers, anti-cheat) do not count. Folders that are too broad, such as a drive root or Program Files, are never used.

**What it does while you play:**
1. It switches the power plan, after saving the previous one.
2. It asks the apps on your list to close. Protected names (Windows, launchers, anti-cheat, avgstef) are always refused.
3. It writes Windows' own pause values (`PauseUpdatesStartTime` / `…ExpiryTime`) for 24 hours. If you already paused updates for longer, nothing changes.
4. It tells avgstef's update scheduler and cleanup reminder to wait.

**Saving the state.** Each change is first written to `%LOCALAPPDATA%\avgstef\game-boost-state.json`.

**Putting it back.** When the game closes, avgstef puts everything back and deletes the state file. It also restores if avgstef closes during a game, or at the next start after a crash or power loss.

## Display check
- Displays and their modes come from `QueryDisplayConfig` and `EnumDisplaySettings`.
- A new refresh rate is first checked with `CDS_TEST`, then applied. It reverts after 15 seconds unless you press **Keep**. Leaving the tab also reverts it.
- "Optimizations for windowed games" and "Variable refresh rate" are `SwapEffectUpgradeEnable` and `VRROptimizeEnable` in `DirectXUserGlobalSettings`.

## Network
| Test | How it measures |
|---|---|
| Router and internet | ICMP ping |
| Game regions | Time to open a TCP connection to AWS regional endpoints on port 443. This works where ping is blocked. |
| DNS | A minimal A-record query over UDP to each public DNS server. |

## Controller & input
- **Controllers:** XInput (`xinput1_4.dll`), read 60 times per second while the tab is open. Empty slots are checked every 2 seconds.
- **Mouse polling rate:** counts `WM_INPUT` raw mouse reports. It is registered only while the tab is visible.
- **Keyboard:** keys are captured only inside the test box. Alt+F4 still works.

## Session reports
- **Sampling:** every 3 seconds during a detected game, with or without Boost.
- **What is recorded:** processor, graphics card (3D engine load) and memory. NVIDIA GPU temperature comes through NVML when the driver provides it.
- **Findings:** the report only uses measured values.
- **Storage:** the last 50 reports are kept in `%APPDATA%\avgstef\game-sessions.json`.

## Performance profiles
- **NVIDIA:** fan, power limit and clock offsets through NVML, the library of the NVIDIA driver. Other cards: fans through LibreHardwareMonitor.
- **Test:** `native/avgstef_native.c` keeps the card busy with a compute shader, writes a pattern to its memory, reads it back and counts wrong values. It stops at 90 °C.
- **Crash safety:** the clocks being tried are written to `performance.json` first. If they are still there at the next start, they are dropped. A second `avgstef.exe --performance-guard` waits for avgstef to end and resets the card.
- **Motherboard fans:** need PawnIO. Without it nothing of the motherboard is touched. After a crash the watchdog leaves these fans at 75% until the next restart.

## Frame rates
- **Source:** Windows' own event tracing (DXGI, Direct3D 9 and the graphics kernel), as PresentMon uses it. Needs administrator rights; nothing is loaded into a game.
- **Comparison:** differences below 3% are called no real difference, because two runs vary that much on their own.
