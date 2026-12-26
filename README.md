<p align="center">
  <img src="assets/avgstef-logo.png" width="104" alt="avgstef logo">
</p>

<h1 align="center">avgstef Control Center</h1>

<p align="center">
  Your games, your fans, your Windows tweaks and your clean-up in one Windows app.<br>
  It shows every change before it happens, measures whether it helped, and can take it back.
</p>

<p align="center">
  <a href="https://github.com/avgstef/control-center/releases/latest"><img alt="Version" src="https://img.shields.io/github/v/release/avgstef/control-center?label=version&color=FF7A1A&labelColor=1c1917"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20and%2011-57534e?labelColor=1c1917">
  <a href="https://github.com/avgstef/control-center/actions/workflows/build.yml"><img alt="Build" src="https://img.shields.io/github/actions/workflow/status/avgstef/control-center/build.yml?branch=main&label=build%20and%20tests&labelColor=1c1917"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-57534e?labelColor=1c1917"></a>
</p>

<p align="center">
  <b><a href="https://github.com/avgstef/control-center/releases/latest">Download</a></b>
  &nbsp;&nbsp;|&nbsp;&nbsp; <a href="#a-look-inside">Photos</a>
  &nbsp;&nbsp;|&nbsp;&nbsp; <a href="#videos">Videos</a>
  &nbsp;&nbsp;|&nbsp;&nbsp; <a href="#safe-by-design">Safety</a>
  &nbsp;&nbsp;|&nbsp;&nbsp; <a href="documentation/README.md">Documentation</a>
  &nbsp;&nbsp;|&nbsp;&nbsp; <a href="CHANGELOG.md">What's new</a>
</p>

<p align="center">
  <img src="assets/previews/tour.webp" width="100%" alt="avgstef in 14 seconds: the last game on Home, a fan curve, a tweak from the internet explained line by line, a change put back, and the overlay in a game">
</p>

## Why avgstef

- **It measures.** The FPS test compares before and after. If a tweak did nothing, avgstef says so.
- **It explains.** Paste a tweak from Reddit or YouTube and see what each line really does. Nothing in it is run.
- **It takes back.** Every change is on one list, with a way back for one, for a day or for all of them.
- **It is free and open.** No account, no adverts, no tracking.

## Download

1. Open the [latest release](https://github.com/avgstef/control-center/releases/latest).
2. Take `avgstef-setup-….exe` to install it, or `avgstef-…-portable.zip` to run it from a folder.
3. Start it. You do not need to install .NET.

**You need** Windows 11, or Windows 10 version 2004 or newer, 64-bit. Fan, power and clock control of the graphics card needs an NVIDIA card.

> [!IMPORTANT]
> **Fan, power and clock control has not been tested on a real graphics card yet.** It has a one minute test, a watchdog and a way back to normal, but only simulated cards have used them so far. Start with small steps. Reports are very welcome.

> [!NOTE]
> The files are not signed yet, so Windows may warn before the first start. Every release has a `SHA256SUMS.txt` and a proof that GitHub built it from this source. See [how to check a download](documentation/build-and-publish.md#install-users).

## A look inside

All photos and videos show the real app with sample data. Click a photo to see it large.

### Home

Your last game with your own recording behind it, one Play button, live readings, the programs that use the most, and quick settings.

<a href="assets/photos/home.webp"><img src="assets/photos/home.webp" width="100%" alt="Home with the last game, the library and the hours of this week"></a>

### Games

- Finds your games from Steam, Epic, GOG, Xbox, Battle.net, EA, Ubisoft and Riot
- Separate settings for each game: refresh rate, graphics card, priority, profile
- Remembers every session with FPS, the slowest 1% and stutters, and says what was different when a game got slower
- **Match check** finds downloads, a slow refresh rate or a muted microphone before a ranked game

<p>
  <a href="assets/photos/games.webp"><img src="assets/photos/games.webp" width="49%" alt="The game library with settings for one game"></a>
  <a href="assets/photos/sessions.webp"><img src="assets/photos/sessions.webp" width="49%" alt="Session reports with FPS, slowest 1% and stutters"></a>
</p>

### Performance

- Fan curve, power limit and clocks for NVIDIA cards, saved in profiles
- New clocks run a one minute test before they are kept
- Processor limits, case fans, live readings and drive health

<p>
  <a href="assets/photos/fans.webp"><img src="assets/photos/fans.webp" width="49%" alt="A fan curve with points that can be dragged"></a>
  <a href="assets/photos/graphics-card.webp"><img src="assets/photos/graphics-card.webp" width="49%" alt="Power limit, core clock and memory clock"></a>
</p>

### Tune

- [119 tweaks](documentation/optimization-catalog.md) in 20 groups, each with its benefit, its drawback and an undo
- Four levels from Eco to Extreme, or choose one by one
- **Try until tomorrow** puts the changes back by itself
- **Check a tweak** explains commands and scripts from the internet
- Remove preinstalled apps, and save the look of Windows as a profile

<p>
  <a href="assets/photos/tune.webp"><img src="assets/photos/tune.webp" width="49%" alt="The Gaming level with a list of changes to review"></a>
  <a href="assets/photos/check-a-tweak.webp"><img src="assets/photos/check-a-tweak.webp" width="49%" alt="A pasted script, explained line by line"></a>
</p>

### Measure

- FPS test with before and after
- Blind test: can you really tell 60 Hz from 165 Hz?
- Network, DNS, display and controller checks

<p>
  <a href="assets/photos/fps-test.webp"><img src="assets/photos/fps-test.webp" width="49%" alt="Two FPS measurements with the answer: no real difference"></a>
  <a href="assets/photos/blind-test.webp"><img src="assets/photos/blind-test.webp" width="49%" alt="A round of the blind test"></a>
</p>

### Overlay

- Live numbers and your own crosshair on top of borderless and windowed games
- Six small cards for your desktop
- Nothing is loaded into the game

<p>
  <a href="assets/photos/overlay.webp"><img src="assets/photos/overlay.webp" width="49%" alt="The overlay with bars in the corner of a game"></a>
  <a href="assets/photos/crosshair.webp"><img src="assets/photos/crosshair.webp" width="49%" alt="The crosshair with its shape, colour and size"></a>
</p>

### Care

- One check for space, updates, drivers, and speed your PC has but does not use
- **Changes** lists everything avgstef changed, with a way back
- **Crashes** explains what Windows wrote down
- Clean-up, startup apps, app installs and updates, drivers, backups

<p>
  <a href="assets/photos/check-up.webp"><img src="assets/photos/check-up.webp" width="49%" alt="The check-up with six things to review"></a>
  <a href="assets/photos/changes.webp"><img src="assets/photos/changes.webp" width="49%" alt="The list of changes, each with a way back"></a>
</p>

<details>
<summary>More photos</summary>
<br>
<p>
  <a href="assets/photos/match-check.webp"><img src="assets/photos/match-check.webp" width="49%" alt="Match check"></a>
  <a href="assets/photos/crashes.webp"><img src="assets/photos/crashes.webp" width="49%" alt="Crashes, explained"></a>
  <a href="assets/photos/widgets.webp"><img src="assets/photos/widgets.webp" width="49%" alt="Widgets for the desktop"></a>
  <a href="assets/photos/live-readings.webp"><img src="assets/photos/live-readings.webp" width="49%" alt="Live readings"></a>
</p>
</details>

## Videos

The whole app in 73 seconds. The players start muted, turn the sound on with the speaker button.

https://github.com/user-attachments/assets/4b0cde4c-542b-4b07-9617-6e8084faf0aa

One video for each part, spoken in English:

<table>
<tr>
<td width="50%" valign="top">

**1. Home**, 1:18<br>Your last game, live readings, quick settings

https://github.com/user-attachments/assets/a00480f2-9d5f-4068-8684-f8f4b1003e3a

</td>
<td width="50%" valign="top">

**2. Games**, 2:01<br>Library, sessions, Game Boost, Match check

https://github.com/user-attachments/assets/26891432-c2cc-4d9e-a774-4ede0eee6b0a

</td>
</tr>
<tr>
<td width="50%" valign="top">

**3. Performance**, 2:16<br>Fans, power, clocks, processor

https://github.com/user-attachments/assets/5c520800-4c3d-452d-a977-8c144ad5899e

</td>
<td width="50%" valign="top">

**4. Tune**, 1:49<br>Tweaks, Check a tweak, preinstalled apps

https://github.com/user-attachments/assets/e640009d-64af-4f2c-be0b-1eabb0f45e43

</td>
</tr>
<tr>
<td width="50%" valign="top">

**5. Measure**, 1:38<br>FPS test, blind test, network, controller

https://github.com/user-attachments/assets/914094c8-28e4-4998-b7fa-40069f6a89e3

</td>
<td width="50%" valign="top">

**6. Overlay**, 1:02<br>Numbers, crosshair, widgets, shortcuts

https://github.com/user-attachments/assets/c45b780b-f1d8-49c7-8643-cdd4c391fe53

</td>
</tr>
<tr>
<td width="50%" valign="top">

**7. Care**, 1:53<br>Check-up, undo, crashes, clean-up, apps

https://github.com/user-attachments/assets/757f6b81-d1ba-49b2-b783-fd96e13c65b2

</td>
<td width="50%" valign="top">

**8. Settings**, 1:04<br>Look, alerts, privacy, reports

https://github.com/user-attachments/assets/ccd4c276-16f5-4a2b-8f6e-4290da51fc61

</td>
</tr>
</table>

Download the videos and their subtitles: [videos](videos/README.md).

## Safe by design

- **Shown, confirmed, checked.** You see each change first. Afterwards avgstef reads it back to make sure it worked.
- **Undo for everything.** The old values are saved before anything changes. The uninstaller offers to put Windows back too.
- **Official sources only.** Apps come from Microsoft's WinGet, drivers and updates from Windows Update.
- **Administrator rights only when needed**, and never without asking.
- **Private.** The [privacy page](documentation/privacy.md) lists every place avgstef contacts, and how to turn each one off.
- **Never** turns off Windows Defender, the Firewall or Windows' core protection, never forces a restart, never touches the BIOS, and never runs commands from an imported file.

## Tested how?

785 automatic tests run on GitHub for every change of the code. On empty test machines (Windows 11 on ARM, Windows Server 2022 and 2025) avgstef also set and undid its tweaks for real, was updated from version 1.0, was ended hard hundreds of times, and ran for five hours. What is left is in the [hardware test](documentation/hardware-test.md): fans, clocks and real games on a real gaming PC.

Something does not work? **Settings, Create a report** writes a file without names, folders or games. Add it to an [issue](https://github.com/avgstef/control-center/issues/new/choose).

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
git clone --depth 1 https://github.com/avgstef/control-center
cd control-center
.\scripts\build.ps1                      # builds and tests
dotnet run --project src\avgstef.App     # starts avgstef
```

Or double-click `build.cmd`. More in [Build and publish](documentation/build-and-publish.md).

## In this repository

| Folder | What is in it |
|---|---|
| [src](src) | The app, in C# and WPF. [Architecture](documentation/architecture.md) |
| [tests](tests) | Unit and integration tests, and the trial on empty Windows machines |
| [native](native) | The small libraries for frames, video and the card test, with their source |
| [installer](installer) | The setup |
| [documentation](documentation/README.md) | Everything written about avgstef |
| [videos](videos) and [assets](assets) | Videos, photos and the logo |
| [marketing](marketing) | The scripts with which avgstef films itself |
| [scripts](scripts) | Build, publish and signing |

Ideas and changes are welcome, see [Contributing](CONTRIBUTING.md).

## Code signing policy

The files are not signed yet. Who builds, approves and signs avgstef, and what a signature covers, is written in the [code signing policy](documentation/code-signing-policy.md).

## License

avgstef is free under the [MIT license](LICENSE). It uses parts of others:

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL 2.0) for fans and sensors, and the [PawnIO](https://pawnio.eu) driver, only if you install it
- Parts of [FFmpeg](https://ffmpeg.org) under the [LGPL 2.1](native/COPYING.LGPLv2.1) for videos, see [native](native/README.md)
- The games in the photos and videos are [Red Eclipse](https://www.redeclipse.net), [SuperTuxKart](https://supertuxkart.net) and [Warzone 2100](https://wz2100.net), all free. Their [licenses](marketing/showcase/README.md)

Covers and trailers in the app belong to their publishers. They are loaded for the games in your library and are not part of this repository.

avgstef is an independent project. It is not connected with Microsoft, NVIDIA or AVG.
