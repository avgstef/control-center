# Changelog

## 2.3.0 — Remember, warn, explain

The first public version since 1.0. The versions 2.0, 2.1 and 2.2 were never published on their own, so everything they brought is in here too: the new design, games with real footage, overlay, crosshair and widgets, fan curves, power and clocks, the FPS test, profiles for every game, and an undo that is exact. See the [photos and videos](https://github.com/avgstef/control-center#a-look-inside), or the [list of every version](https://github.com/avgstef/control-center/blob/main/CHANGELOG.md).

**Which file?** `avgstef-setup-2.3.0.exe` installs avgstef and keeps the settings of version 1.0. `avgstef-2.3.0-portable.zip` runs from a folder.

**Not tested yet:** fan, power and clock control has never run on a real graphics card, only on simulated ones. Start with small steps. **Performance, Back to normal** gives control back to the card.

### New

- **Every session is remembered.** Average FPS, the slowest 1%, stutters, graphics driver, profile and screen. When a session was clearly different from the last ones, one sentence says so and names what else was different. Counting frames needs administrator rights; without them the report says that they are missing.
- **Changes** (Care) lists everything avgstef changed on this PC: tweaks, removed apps, startup apps, DNS and the Windows look. Put back one change, a whole day or all of it.
- **Try until tomorrow** (Tune) applies the same changes and puts them back by itself at six in the morning, also when avgstef was closed. **Keep** makes them stay.
- **Check a tweak** (Tune) reads commands, .reg, .bat and .ps1 files from the internet and says what each line does: useful, not about speed, does nothing, harmful or unknown. Nothing in the text is ever run. What avgstef has itself can be chosen with its normal review and undo.
- **Speed you have but do not get** (Care, Check-up): memory below its rated speed, one memory channel, refresh rate, a monitor cable in the mainboard, Resizable BAR, the slot of the graphics card, and limits of the power plan. With the steps to fix it.
- **Crashes** (Care) reads what Windows recorded about blue screens, sudden restarts, graphics driver and game crashes. It keeps apart what Windows recorded, what was going on at that time, and what is only likely.
- **Match check** (Games): a waiting restart, downloads, refresh rate, a muted microphone, space, connection and power in three seconds. **Clean match** pauses avgstef's overlay, crosshair and case fan control until the match is over, on request or always for chosen games.
- **Alerts that help.** They name the program behind the load, notice a graphics card that is hot without a game, also work while the window is minimized, and stay silent during games.
- **Search for everything** with Ctrl+K: pages, every tweak, settings, your games and simple actions. A tweak is only shown, never applied from there.

### Better

- **The setup shows what avgstef looks up on the internet** and lets you turn it off before the first start. Settings has the same switches.
- **Seven areas instead of nine places and hidden pages:** Home, Games, Performance, Tune, Measure, Overlay and Care, each with tabs. Every old place opens its new tab.
- **Calmer look.** Solid surfaces with readable text, glass only in the sidebar, six text sizes, one set of controls. Orange means action or choice; measurements are grey and only change colour when something is wrong.
- **A switch works at once, a check box chooses for the next step.** Settings save themselves, with an Undo.
- Drivers that come with Windows are hidden until wanted and no longer look 20 years old.
- Performance profiles and Clean match in the menu of the notification area.
- **Movement that explains.** A page comes from the side of the tab or place you clicked, and the line under the tabs glides along. Rows close up when one goes away, bars and numbers run to their value, sliders and the fan curve move to a new profile, and a line runs while avgstef is checking. All of it stops with **Animations** in Settings or in Windows.
- One focus ring for the keyboard, messages are read out by screen readers, and motion follows the setting in Windows.

### Removed

- **Allow Intel TSX** and **Turn off Defender and TPM event loggers** are no longer offered in Tune. The first opened a data leak in Intel processors, the second was refused by Windows. Whoever turned one on can still undo it.

### Fixed

- **Undo everything when uninstalling.** The uninstaller offers to put Windows back first and never deletes the saved originals of tweaks that are still active.
- avgstef's own libraries stay in the protected program folder instead of the temporary folder. The download without setup is therefore a zip with a few files.
- Some videos could write past their picture memory.
- Fans, power and clocks: the safety mark stays until the hardware was really reset, profiles change one after another, and errors of the hardware library no longer end the control.
- Undo also knows registry keys that appeared after the first time, such as those of a new graphics card.
- Registry and driver backups are checked before they are restored.
- A cancelled installation no longer blocks the queue. A failed update check says so and waits.
- Unreadable settings files are kept as a copy, and two changes at the same time no longer overwrite each other.
- Boot settings are read correctly on Windows in every language.
- **Restart as administrator** waits long enough for the old window to close.
- **Tune** keeps what you unticked when you answer the question with Cancel. It used to tick everything again.
- **Home** shows the memory and the temperature in full on PCs with much memory.
- **Starting avgstef again opens its window** when it sits in the notification area. Until now nothing happened, and restarting as administrator could end without any window.
- A message at the start, for example that avgstef could not start, no longer disappears before anybody can read it.
- **This PC** on Home shows its four readings two by two in a narrow window instead of breaking the words into letters.
- The tabs of Performance open at their beginning, not where the last one was scrolled to. Short texts on This PC and Drivers are no longer cut off in a narrow window.
- **Undo** works for memory compression and page combining when they were off before and the SysMain service is not running. A tweak that Windows refused no longer counts as something to undo, and leaves no empty key behind.
- **Turn off news and interests** is only offered on Windows 10, which has them. Windows 11 protects this setting and refused it.
- **The setup starts on Windows on ARM.** Windows took it for AVG Antivirus, because both names begin with the same letters, and refused it.
- The notice about Windows 10 comes once instead of at every start, and no longer speaks of upcoming modules.
- **Network** keeps showing which program uses the connection when a match check runs at the same time.

## 2.2.0 — Trust

This version adds almost nothing new. It makes sure that what avgstef promises is true.

- **Fans and clocks come back after a restart.** Install avgstef for all users, then choose **Bring them back** on the Performance page. Windows asks once. The setup now installs for all users and replaces an older installation for one user; settings and backups stay.
- **Safe after a crash.** If avgstef or the PC stopped while fans or clocks were changed, the next start really puts them back. After a crash with an overclock, avgstef keeps normal clocks and asks what to do. Overclocks tested on another graphics card are tested again.
- **Exact undo.** Every kind of registry value comes back as it was. Undo only writes to places its own tweak lists, and removes only empty keys that avgstef made.
- **Seven switches are gone,** because they take real protection away: VBS and memory integrity, Spectre and Meltdown fixes, exploit protection, kernel object protection, SmartScreen, all Windows updates, and AMD's heat limit. If you turned one on, it is first in the tweak list and Undo still works.
- **Two tweaks were corrected.** "Reserve less CPU" writes a value that Windows accepts, and "Raise the priority of games" only sets what Windows reads. If you use the first one, apply it once more.
- **Scheduled task tweaks work on every PC.** Until now one missing task, for example without Office, stopped the whole tweak.
- **What leaves this PC** is listed in Settings, with a switch for each place.
- **New versions.** avgstef asks GitHub once a day and tells you once. Nothing is installed by itself.
- **Clear errors.** Known problems are explained in plain words. **Create a report** writes a file for people who help, without names, folders or games.
- **Overlay and crosshair** appear on the monitor the game runs on.
- **Normal rights for everything you start.** Games, launchers and web pages opened from an avgstef with administrator rights no longer get those rights.
- **Safer inside.** FFmpeg 7.1.6, downloads that check every redirect and size, cleanup that cannot be led to other folders by a link.

## 2.1.0 — Fans, clocks and proof

- **Performance.** Profiles for fans, power and clocks. The graphics card gets its own fan curve that you drag with the mouse, a power limit and, on NVIDIA cards, core and memory clocks. New clocks run a one minute test that checks every result; if the card makes a mistake or the PC crashes, the old clocks come back. Fans run at full speed from 87 °C, whatever the curve says, and a small watchdog resets everything if avgstef ends unexpectedly.
- **Processor and case fans.** Possible with the optional PawnIO driver. avgstef asks first, because FACEIT Anti-Cheat blocks it, and can remove it again.
- **Processor.** Turbo, highest speed, speed or saving power, and cores that never sleep.
- **A profile for every game.** Chosen on the Games page, used while the game runs.
- **FPS test.** Measures average FPS, the slowest 1% and stutters, and compares two runs in plain words.
- **FPS in the overlay,** with the slowest 1%.
- **Network.** Find and use the fastest DNS, measure the delay to game servers, and see which app uses the connection.
- **Crosshair** in four shapes, and **shortcuts** you can change.
- **23 more tweaks,** for example for Edge and Chrome in the background, Copilot, Recall, voice chat volume and update uploads.
- **Scrolling** glides longer, with four levels in Settings.

## 2.0.0 — Calm, native and built around your games

A complete redesign: dark glass with your wallpaper behind it, light in your accent colour, and controls where you need them.

- **Home.** Your last game with real footage, its logo, what you played and one Play button. Below it: the covers of your games, your week, live readings with graphs, the apps that use the most right now, quick settings and storage. Things that need attention show up as one line with one button.
- **Glass.** The blurred wallpaper shines through the window, also on PCs where Windows' own transparency is removed. Settings has four levels, and four for the light.
- **Motion.** Pages, covers, numbers, rings, switches and buttons move. One switch in Settings turns all of it off.
- **Videos play on every PC.** avgstef brings its own small decoder, so Windows Media Player is not needed.
- **Play from everywhere.** The card at the bottom left starts your last game and switches Game Boost.
- **More games found.** Epic games are found without the Epic launcher's own files, and Roblox is found too.
- **New icon** in the taskbar, the window, the notification area and the installer.
- **Games.** Your library as a list, with everything about the chosen game next to it: settings that apply while it runs, past sessions, size and folder.
- **Refresh rate per game.** avgstef switches your main display when the game starts and back when it closes.
- **Real footage.** avgstef shows your own recording of a game when there is one, and otherwise the publisher's trailer and pictures from Steam, the Microsoft Store or the game's own website. You can choose your own clip for each game, or turn the downloads off in Settings.
- **Overlay.** Live numbers on top of borderless and windowed games, in three styles and four corners. Alt+O shows or hides it. Nothing is loaded into the game.
- **Widgets.** Six cards for your desktop that line up by themselves.
- **Blind test.** Find out if you can really tell two refresh rates apart in your own game.
- **Tune and Care.** Four performance levels with every change listed first, and one check for space, updates, drivers and startup apps.
- Closing the window keeps avgstef in the notification area while the overlay or a widget is on. Starting avgstef twice opens the running window.
- `avgstef.exe --demo` shows the app with a sample library and changes nothing on your PC.
- A refresh rate changed on Home goes back by itself after 15 seconds unless you keep it.
- avgstef opens where you closed it.
- Older settings are moved to the new look once. Your accent colour stays.
- Safety is unchanged: everything is still confirmed before it happens, backed up and undoable.

## 1.3.0 — Cleaner, simpler pages

Every page was trimmed down so the important things stand out, in the spirit of a simple game-optimizer look.

- **Simple page header.** Just the page name and a few stat cards (icon, big number, label, and a ring for percentages). The orbit graphics, greeting, summary line and related-page bubbles are gone. Hover a card for what it means.
- **No more guides popping up.** The "How it works" overlay and the guide that opened on a page's first visit were removed.
- **Flat, calm cards.** No glowing rims or glow underlines. Tabs are quiet icon pills; the chosen one is filled with your accent colour.
- **Less text everywhere.** About 60 explanation lines moved into tooltips: hover a title to read them. List rows show one line of description, and the full text is in the tooltip.
- **Optimization.** Presets are compact cards. The 17 category chips became one category drop-down next to the search. Each tweak is one tidy row: name, risk dot, warning icon for expert tweaks, status, and small Undo and Details buttons. The action bar shows only "N selected" and "Apply N selected".
- **Overview.** Processor and memory cards with ring gauges and live graphs, network with upload and download, one compact "This PC" card, and short quick actions. The header shows health, uptime, permissions and battery instead of repeating CPU and memory.
- **Drivers.** The device-class chips became a drop-down; shorter buttons.
- **Apps & Updates, Debloating, Maintenance, Recovery, Personalization, Hardware Monitor, Gaming, Settings.** Shorter labels, icon buttons for refresh, undo, show and delete, one-line rows, and startup apps now use on/off switches. The empty "Temperatures & fans" card was removed.
- Safety is unchanged: everything is still confirmed before it happens, backed up and undoable.

## 1.2.0 — New look: glass design, visual guides and a true full screen

### Fixed: full screen cut off the top bar and dock
- Maximizing avgstef now fills exactly the usable part of the screen, on every display scaling and on every monitor, so the top bar and the bottom dock are always fully visible. The taskbar stays visible, and a taskbar set to auto-hide can still slide in.

### New look for every page
- **Glass design.** Cards, tiles and dialogs are floating glass panels with a lit top edge and a glowing gradient rim in your accent colours. The background has a deeper aurora glow. It all follows your accent, surface style and glow settings.
- **Page header 2.0.** A holographic header with an orbiting module orb. Live figures are graphic tiles linked by a flowing line, and shares such as CPU or memory load get a ring gauge. Hover any tile to see what the figure means.
- **Graphic tabs.** Gaming, Apps & Updates and Maintenance switch sections with icon tiles, each with a one-line hint. Other choice buttons are glowing pills.
- **Better tooltips.** Glass tooltips that wrap longer explanations.

### New: visual guides and help
- **How it works.** Every page has a How it works button that opens a visual guide: three or four illustrated steps linked like a flow chart, plus tips.
- **First visit.** A page's guide opens by itself the first time you visit that page. Turn this off in the guide, or turn it back on in Settings › Startup › Show page guides again.
- **Inline hints.** Small ? bubbles explain things right where you need them, for example Debloat presets, how Game Boost detects games, and cleanup reminders.

## 1.1.0 — Gaming and Apps & Updates

### New: Gaming
A new Gaming page, with eight tabs.

- **Library.** Your installed games, found in Steam, Epic Games, GOG, Xbox / Game Pass, Battle.net, EA app, Ubisoft Connect and Riot Games. avgstef reads each launcher's own files and never changes them.
  - Covers from Steam's cache or the game's logo, with the program icon or first letter as a fallback.
  - Sizes, search, a filter chip for each launcher, a Play button and the store page.
  - **Add a game** for anything avgstef did not find.
- **Per-game Windows settings.** Each one is stored where Windows keeps it, so it also shows in Windows' own Settings and the game's Properties:
  - which graphics card the game uses (important on laptops with two GPUs);
  - fullscreen optimizations on or off;
  - high-DPI scaling override;
  - CPU priority every time the game starts.

  Change program fixes a wrongly guessed .exe. Windows defaults removes avgstef's entries again.
- **Game Boost.** When a game from your library starts, avgstef can:
  - switch to the High performance or Ultimate Performance plan;
  - ask apps you chose (Discord, browsers…) to close, like clicking their X;
  - pause Windows Update with Windows' own pause, for 24 hours at most;
  - hold its own update checks and reminders.

  Everything goes back when the game closes. If avgstef or the PC closes mid-game, it is restored at the next start. Windows, launchers and anti-cheat are never closed, and nothing is force-killed.
- **Display check.** Catches monitors running below their refresh rate (for example a 165 Hz screen at 60 Hz) and sets the best rate in one click. Windows tests the mode first, and it reverts by itself after 15 seconds unless you keep it. Also shows HDR state, and switches Windows' "Optimizations for windowed games" and "Variable refresh rate".
- **Network for games.** Ping, jitter and packet loss to your router and the internet, connection time to 12 game regions worldwide, and a DNS speed test of 5 public DNS servers. Results come with plain advice (Wi-Fi delay, closest region, bufferbloat).
- **Controller and input tester.**
  - XInput controllers: buttons, sticks, triggers, stick-drift detection and a vibration test.
  - Your mouse's real polling rate, measured with raw input.
  - A keyboard tester showing rollover and key-chatter detection.
- **Gaming tweaks.** The gaming-related tweaks (Gaming, GPU, CPU, Input, Network, Power, Boot & timers) with the same presets, cautions, verification and undo as Optimization.
- **Cleanup for gamers.** DirectX, NVIDIA, AMD and Intel shader caches, Steam shader pre-caches, Steam, Epic and Battle.net web caches, and game launchers that start with Windows.
- **Session reports.** After each game: processor, graphics card and memory use (average and peak), NVIDIA GPU temperature when the driver reports it, and what limited the game (CPU-bound, GPU-bound, capped, memory nearly full).

### Changed
- **Software Manager and Update Center are merged into Apps & Updates.** It has four tabs: Discover, Installed, Updates and Queue & history.
  - The Updates tab is the former Update Center: app updates with pinning and the maintenance window, plus Windows and driver updates.
  - Links that opened the Update Center now open this tab.
- The Home hub has a Gaming bubble in place of Update Center. Related-module links on each page are updated to match.

### Fixed
- A startup app switch that you cancelled, or that Windows refused, now flips back to show the real state (Maintenance and Gaming).

---

## 1.0.0 — final release

### New
- **Expert tweaks (52).** Everything from your EXM and BareFox scripts that was left out before is now in avgstef, except items named EXM. Each one has an amber caution next to it saying what can go wrong.
  - Turn them on with **Show expert tweaks** on the Optimization page.
  - Presets never select them, and neither does "Select shown".
  - The confirmation dialog repeats each caution.
  - Every expert tweak is backed up, verified and can be undone, like all the others.
  - Areas covered: boot timers (bcdedit), power plan (powercfg, Ultimate Performance), GPU driver values (NVIDIA and AMD), memory (compression, page combining, cache, Prefetch), network (Nagle per adapter, bufferbloat fix, DNS cache), scheduled tasks, diagnostic loggers, security (VBS/HVCI, Spectre/Meltdown, CFG/SEHOP/ASLR, SmartScreen, TSX) and Windows Update (automatic updates off, full block, maintenance off).
- **Driver keys are found for your hardware.** GPU tweaks go to your graphics card's own driver key, matched by vendor. Nagle tweaks go to each network adapter. USB power tweaks go to each USB device. MSI mode only goes to display adapters that support it. The original scripts guessed `\0000` or wrote to keys Windows does not read.
- **Windows tools with undo.** bcdedit, powercfg, the Task Scheduler, the Memory Manager agent and netsh run from System32 with fixed, checked arguments. avgstef saves the previous value of each so it can be undone.
- **One-time actions:** flush DNS, reset Winsock, restore default power plans, remove stock power plans, clear and restore app execution options (with a `.reg` backup), and uninstall or reinstall Microsoft Edge with Microsoft's own uninstaller (WebView2 is kept).
- **Tweak search.** Search the Optimization page by name, description, category or registry value name.
- **Start with Windows.** A new Startup card in Settings has "Start avgstef with Windows" and "Start minimized". It uses your own startup list, so no administrator rights are needed.
- **Two new standard tweaks**, both in the Balanced, Gaming and Extreme presets: telemetry scheduled tasks off, and Office telemetry tasks off.

### Improved
- **Optimization page.** The whole page scrolls, so presets, filters and the list fit at 1366×768. The Apply bar stays pinned at the bottom. A category only shows when it has tweaks.
- **Tweak details** list Windows tool changes (boot, power, tasks) next to registry values. Device-matched values are summarised, for example "1 (2 keys)" or "set on 1 of 3 keys".
- **Snapshots.** Restoring a configuration snapshot shows the caution of any expert tweak it would apply.
- **Registry backups** skip device-matched keys, which `reg export` cannot read as a pattern.

### Fixed
- Removed out-of-date text: "Phase 1 is read-only" in the welcome notification and on the About card, "Coming in later phases" in Settings, and "Not measured yet" on the Overview page (those features exist now).
- Boot settings on non-English Windows: Yes/No values that bcdedit prints in the display language (for example Igen/Nem or Ja/Nein) are recognised and restored correctly.
- The action bar no longer says Windows Update is never touched. Only Windows Defender and the Firewall are never turned off.

### Earlier in 1.0 (release candidate)
- Smooth scrolling everywhere, at your display's refresh rate.
- Home: the avgstef title is readable, and the processor card shows your CPU model.
- 53 standard tweaks in categories, with Power Saver, Balanced, Gaming and Extreme Performance presets.
- Debloat shows real app logos and names, and has search.
- Drivers page layout fixed at small window sizes.

### Safety, unchanged
- Nothing changes until you confirm.
- A restore point is made first when System Protection is on.
- avgstef never restarts Windows for you, never elevates silently, never downloads and runs third-party programs, and never turns off Windows Defender or the Firewall.
