# Testing checklist (1.0 release candidate)

Build and test first:

```powershell
.\scripts\build.ps1            # restore, build, unit tests
dotnet test                    # unit + integration tests (integration tests only read the system)
dotnet run --project src\avgstef.App
```

Then walk through these on Windows. Items marked **(admin)** need "Restart as administrator".

## Look and feel
- [ ] Home hub shows "All 11 modules ready", bubbles open their pages, connectors flow.
- [ ] Every page has a hero with live stats and related-module bubbles.
- [ ] Settings → Personalize: change look, accent, custom colour, surface, glow, corners, size, motion, dock (left/bottom), pattern, font, your name. Each change appears instantly and survives a restart.
- [ ] Font: with SF Pro installed, Auto and San Francisco use it; Segoe UI switches back.

## Personalization (Phase 6)
- [ ] Toggle App mode and Windows mode: Windows switches immediately; Undo restores.
- [ ] Taskbar alignment/search/Task view: taskbar updates; "Combine buttons" shows the Restart Explorer banner.
- [ ] Widgets on a protected build: avgstef says Windows refused, nothing changes.
- [ ] Choose a wallpaper; the preview updates.
- [ ] Save current look, export it, delete it, import it again; applying shows the list of changes first.
- [ ] Import a file with an unknown option: it is ignored with a warning.

## Updates and drivers (Phase 7)
- [ ] Update Center lists WinGet updates; pin one; "Update all" skips it; updating verifies.
- [ ] "Check Windows Update" lists pending updates (or says Windows is up to date) within a few minutes.
- [ ] Update history loads.
- [ ] Schedule settings stick after a restart.
- [ ] Drivers lists devices quickly enough, filters work, details show hardware IDs, copy works.
- [ ] Problem devices (if any) show a readable explanation.
- [ ] **(admin)** Back up drivers creates a backup listed in Recovery.
- [ ] Hardware Monitor: GPU load moves while a game or video runs; ranges 1m/5m/15m/1h work; drive counters appear (more as admin).
- [ ] Alerts: set CPU alert to 80% and run a CPU-heavy task for over a minute; one notification appears.

## Maintenance (Phase 8)
- [ ] Cleanup scans automatically; sizes appear; browser caches show "Close … first" while the browser runs.
- [ ] Clean selected: confirmation lists categories; freed space is reported; a re-scan shows less.
- [ ] Recycle Bin is not pre-selected; emptying works when chosen.
- [ ] Startup apps: turn one off and on; Task Manager shows the same state.
- [ ] Large files: search your profile; "Show in folder" opens Explorer; "Move to Recycle Bin" works and can be restored.
- [ ] Storage tab shows drives; Storage Sense and Disk Cleanup open.

## Packaging
- [ ] `.\scripts\publish.ps1` produces a folder with avgstef.exe that runs on a PC without .NET.
- [ ] `.\scripts\publish.ps1 -Installer` builds the setup; install, start, uninstall (choose keep/remove data).

## 1.0.0 additions
- [ ] Optimization: search filters the list. With **Show expert tweaks** off, no expert tweaks are listed or counted in the categories.
- [ ] Turn on expert tweaks: the amber banner and one-time actions appear, and each expert card shows its caution.
- [ ] Apply one expert tweak as administrator (suggested: `power.active-cooling`): the confirmation lists the caution, Details shows the powercfg row, and Undo restores the previous value.
- [ ] `boot.dynamic-tick`: apply, check `bcdedit /enum {current}` shows `disabledynamictick Yes`, undo, check it is gone.
- [ ] `gpu.nvidia-latency` / `gpu.amd-power-gating`: only available with that vendor's card; Details shows the value from your card's own driver key after applying.
- [ ] One-time action "Flush the DNS cache" works without administrator rights.
- [ ] Settings › Startup: turn on "Start avgstef with Windows", save, sign out and in. avgstef starts minimized. Turn it off and the entry is gone from Maintenance › Startup apps.

## 1.1.0 additions
- [ ] Apps & Updates: the Discover, Installed, Updates and Queue & history tabs work. Updates shows app updates with pinning and the Windows Update section. A notification link to updates opens this tab.
- [ ] Gaming › Library: your games from each launcher appear with covers or icons. Search and launcher chips filter. Play starts a game.
- [ ] Add a game, then remove it again.
- [ ] Per-game settings: set "High performance GPU", then Save. Windows Settings › Display › Graphics shows the same choice. Windows defaults removes it.
- [ ] Game Boost: turn it on, add Discord to the list, start a game. The power plan changes (`powercfg /getactivescheme`), and a notification says what Boost did. Close the game: after about 6 seconds the plan is back and a session report appears.
- [ ] Kill avgstef during a boosted game, then start it again. The "Game Boost settings restored" notification appears and the plan is back.
- [ ] Display: on a high-refresh monitor set to 60 Hz, "Use … Hz" switches. Doing nothing reverts it after 15 seconds; Keep keeps it.
- [ ] Network: Test latency fills every row. Test DNS ranks the servers.
- [ ] Input: a controller shows buttons and sticks, and Vibrate works. Moving the mouse shows about 1000 Hz on a gaming mouse. The keyboard box shows held keys.
- [ ] Cleanup: the scan shows shader caches; Clear asks first. Launchers that start with Windows can be switched off.

## 1.3.0 additions

- [ ] Maximize the window at 100 %, 125 % and 150 % scaling: the top bar and dock are fully visible.
- [ ] Every page header shows the title and stat cards only; percentages show a ring; hovering a card explains it.
- [ ] Optimization: category drop-down filters the list; presets select tweaks; Details and Undo icons work; "Apply N selected" updates.
- [ ] Drivers: device-class drop-down filters the list.
- [ ] Maintenance › Startup apps: switches turn apps on and off and reflect the real state after Refresh.
- [ ] Hover titles that lost their explanation line (Settings, Game Boost, Recovery…): the tooltip shows it.

## 2.3.0 additions

- [ ] Play a game twice for more than five minutes as administrator, then a third time with a lower frame rate limit. Games › Sessions shows FPS for all three and says that the third had fewer frames.
- [ ] Without administrator rights the report says that frame rates are missing, and why.
- [ ] Tune › Try until tomorrow with one tweak. Care › Changes shows it on trial. Set the clock of Windows to the next day at seven: the tweak goes back within a minute and a message says so. Set the clock back.
- [ ] Care › Changes: put one change back, then a day. Each value is the old one again.
- [ ] Turn a startup app off and change the DNS: both are in the list and go back from there.
- [ ] Tune › Check a tweak: drop a .reg file on the page. The lines are explained and nothing in the registry has changed.
- [ ] Care › Check-up: memory, slot and Resizable BAR agree with GPU-Z and CPU-Z.
- [ ] Care › Crashes agrees with the Event Viewer.
- [ ] Mute the microphone, then Games › Match check: it says so, and **Unmute** works.
- [ ] Clean match with a case fan on a curve: overlay and crosshair disappear, the mainboard controls the fan, and all of it is back after the game.
- [ ] Ctrl+K finds a tweak, a game, a setting and a profile.
- [ ] Windows' Narrator reads out the result of the check-up and new notifications.
- [ ] Click through the tabs of an area to the right and back: the page comes from that side and the line glides along.
- [ ] Care, Changes: put one change back. Its row goes away and the ones below close up.
- [ ] Performance: choose another profile. The sliders glide, and the temperature does not start again at zero.
- [ ] Settings, Animations off: nothing moves on any page, and every number is there at once.
