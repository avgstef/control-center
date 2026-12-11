# Phase 1 completion report: Foundation

## Status

**Implemented and reviewed. Build, test and launch verification on Windows is still pending.**

Phase 1 was written in an environment without the .NET SDK or a Windows desktop, so the solution has not been compiled,
its tests have not been run, and the UI has not been launched yet. The code was reviewed by hand (XML well-formedness of
every XAML/project file was checked automatically, and every resource key and icon reference was cross-checked), but a
real `dotnet build` is the only proof. Per the roadmap rule, Phase 2 does not start until the steps under
[Verification checklist](#verification-checklist) pass.

## What was implemented

- **Solution from scratch:** `avgstef.sln` with six source projects and two test projects, .NET 10 LTS, central package
  management, shared build properties, SDK pinning, `.editorconfig`, `.gitignore`, Git repository.
- **Architecture:** Core (abstractions + pure logic) → Infrastructure / WindowsIntegration (implementations) →
  App (MVVM, DI composition root). Module catalog in `avgstef.Modules`, design system in `avgstef.Resources`.
- **Application shell:** borderless custom window (WindowChrome, own caption buttons, Windows 11 rounded corners and
  dark frame), sidebar navigation driven by the module catalog, top bar with page title, global search (`Ctrl+K`),
  live status chips, notification center with unread badge, animated page transitions, ambient neon glows,
  narrow-window layout adaptation.
- **Design system:** graphite/black palette with neon orange and electric cyan accents, typography scale, 38 custom
  outline icons drawn as geometries, styles for cards, buttons, tiles, chips, segmented options, toggle switches,
  search box, meters, scrollbars and tooltips; reusable `GeometryIcon`, `Sparkline` and `TransitionContentControl`.
  Accent color switches live.
- **Dashboard (real data):** Windows product/version/build/architecture, compatibility notice, system status, uptime,
  privilege level, CPU name and live utilization with history graph, memory with history, network down/up with
  history, fixed drives with usage meters, battery, quick actions to Windows tools, recent activity, and a
  "not measured yet" section for GPU, temperatures, drivers, pending updates and startup apps.
- **Settings:** accent, animations, refresh rate, notification preference, log level, log retention; Save/Revert/
  Restore defaults; storage locations with Open buttons; planned settings listed honestly; About.
- **Planned module pages:** each unbuilt module states its phase and planned capabilities, with no actions.
- **Infrastructure:** JSON settings with validation, repair, atomic writes and corrupt-file backup; structured
  JSON-lines file logging with runtime level control and retention; in-memory activity log; notification service;
  global exception handling; `asInvoker` manifest with Per-Monitor-V2 DPI awareness.
- **Tests:** 94 unit test cases (settings, logging, formatting, calculators, compatibility, health, catalog,
  battery mapping, navigation, search, live status, dashboard, settings view model, notification center,
  converters) and 8 read-only integration tests (real system info, real performance sampling, real DI container,
  log output).
- **Documentation:** README, architecture, modules, configuration format, installation and build, troubleshooting,
  roadmap, this report. Build and publish scripts. Installer folder with Phase 8 plan.

## Files and projects created

```text
avgstef.sln, global.json, Directory.Build.props, Directory.Packages.props, .editorconfig, .gitignore, README.md, LICENSE
assets/        avgstef.ico, avgstef-logo.png
scripts/       build.ps1, publish.ps1
installer/     README.md
documentation/ architecture.md, modules.md, configuration.md, build-and-publish.md, troubleshooting.md, roadmap.md, phase-1-report.md
src/avgstef.Core/              Configuration/, SystemInfo/, Modules/, Activity/, Notifications/, Formatting/, Collections/, Results/
src/avgstef.Infrastructure/    Configuration/ (AppPaths, JsonSettingsService), Logging/, Activity/, Notifications/
src/avgstef.WindowsIntegration/ Native/, SystemInfo/ (provider, performance source, battery mapper), Shell/
src/avgstef.Modules/           ModuleCatalog.cs
src/avgstef.Resources/         Themes/ (Colors, Typography, Icons, Controls, Theme), Controls/ (GeometryIcon, Sparkline, TransitionContentControl)
src/avgstef.App/               App.xaml, MainWindow.xaml, Views/, ViewModels/, Services/, Converters/, Composition/, app.manifest, publish profile
tests/avgstef.UnitTests/       Core/, Infrastructure/, App/, Fakes/
tests/avgstef.IntegrationTests/ WindowsIntegrationTests.cs
```

## What functionality works (by design; to be confirmed by the checklist)

Everything listed under "What was implemented". No feature in Phase 1 modifies Windows. The only external actions are
opening Windows' own tools and folders on request.

## Tests performed

| Check | Result |
|---|---|
| Every `.xaml`, `.csproj`, `.props` and manifest file parses as XML | Passed |
| Every `StaticResource`/`DynamicResource` key and every icon key referenced in XAML and C# exists | Passed |
| `dotnet build` | **Not run (no .NET SDK in the authoring environment)** |
| Unit and integration tests | **Not run** |
| UI launch | **Not run** |

## Verification checklist

Run on a Windows 10/11 x64 machine with the .NET 10 SDK:

1. `.\scripts\build.ps1`: restore, build, unit tests and integration tests must all pass.
2. Launch `src\avgstef.App\bin\Release\net10.0-windows\avgstef.exe`. Confirm:
   - the window opens on the dashboard with your machine name, Windows version and build;
   - CPU % appears after one refresh interval and the graphs grow;
   - drives, memory, network and battery show plausible values;
   - the sidebar navigates to every module; planned modules show their phase;
   - `Ctrl+K`, type "drivers", `Enter` opens Drivers;
   - Settings → Electric cyan → Save changes recolors the UI; the notification appears;
   - quick actions open the corresponding Windows tools;
   - minimize, maximize/restore (button and double-click) and close work; resizing to the minimum keeps the layout usable.
3. `.\scripts\publish.ps1` produces `artifacts\publish\win-x64\avgstef.exe`, which starts on its own.

Report any build error or runtime problem back with the log file; fixes happen before Phase 2.

## Known issues and limitations

- Not yet compiled or launched (see Status). Some compile-time or XAML runtime issues may need fixing on first build.
- GPU, temperatures, fan speeds, driver status, pending updates and startup apps are not measured in Phase 1.
- Activity history is in memory only (SQLite arrives in Phase 2).
- No installer or code signing yet (Phase 8). Unsigned executables may trigger SmartScreen.
- Snap Layouts flyout on hovering the maximize button is not available with the custom caption buttons
  (Windows snapping by drag and `Win+Arrow` still works).
- Light theme is not provided; avgstef is dark-only by design for now.
- The license is MIT as a placeholder; change it if you intend a different license.

## Next phase

Phase 2 (System detection): WMI-based CPU/GPU/RAM/storage detail, capability detection, sensor library evaluation,
the Hardware Monitor page, SQLite history, and the profile file format.
