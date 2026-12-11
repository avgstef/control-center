# Architecture

avgstef is a modular WPF application using MVVM and dependency injection. Dependencies point inward:
the UI depends on abstractions, and Windows-specific code is isolated behind interfaces so it can be
replaced with fakes in tests.

```text
                    ┌──────────────────────────┐
                    │        avgstef.App       │  WPF shell, views, view models,
                    │  (avgstef.exe, WinExe)   │  composition root, app services
                    └───────┬───────────┬──────┘
                            │           │
          ┌─────────────────┘           └──────────────────┐
          ▼                                                ▼
┌──────────────────────┐   ┌───────────────────────┐   ┌──────────────────────┐
│  avgstef.Resources   │   │    avgstef.Modules    │   │ avgstef.Infrastructure│
│ design system: theme,│   │ module catalog (and   │   │ JSON settings, JSON   │
│ icons, styles,       │   │ feature modules from  │   │ logging, activity log,│
│ GeometryIcon,        │   │ Phase 2 on)           │   │ notifications, paths  │
│ Sparkline, transitions│  └──────────┬────────────┘   └──────────┬────────────┘
└──────────────────────┘              │                           │
                                      ▼                           ▼
                    ┌──────────────────────────┐   ┌──────────────────────────┐
                    │       avgstef.Core       │◄──│ avgstef.WindowsIntegration│
                    │ interfaces, models, pure │   │ Win32 / registry / shell │
                    │ logic. No dependencies.  │   │ implementations           │
                    └──────────────────────────┘   └──────────────────────────┘
```

## Projects

| Project | Target | Responsibility |
|---|---|---|
| `avgstef.Core` | `net10.0` | Domain models and service interfaces (`ISettingsService`, `ISystemInfoProvider`, `IPerformanceSource`, `IShellLauncher`, `IActivityLog`, `INotificationService`, `IModuleCatalog`), plus pure, testable logic: settings validation, CPU and network rate calculation, compatibility assessment, health evaluation, formatting, rolling series. No third-party dependencies. |
| `avgstef.Infrastructure` | `net10.0` | Platform-neutral implementations: `JsonSettingsService` (atomic writes, validation, corrupt-file backup), `JsonLinesFileLoggerProvider` (structured logs, runtime level switch), `LogFileMaintenance`, `InMemoryActivityLog`, `NotificationService`, `AppPaths`. |
| `avgstef.WindowsIntegration` | `net10.0-windows` | Windows-specific implementations. Phase 1 is strictly read-only: registry reads, `GetSystemTimes`, `GlobalMemoryStatusEx`, `GetSystemPowerStatus`, `NetworkInterface` statistics, `DriveInfo`, elevation check, and shell launching of built-in tools. |
| `avgstef.Modules` | `net10.0` | `ModuleCatalog`: the single source of truth for every module's id, title, icon, roadmap phase and availability. Navigation, the sidebar and search are driven from it. Feature modules are added here from Phase 2 on. |
| `avgstef.Resources` | `net10.0-windows` (WPF library) | The design system: colors, typography, icon geometries, control styles, and reusable controls (`GeometryIcon`, `Sparkline`, `TransitionContentControl`). |
| `avgstef.App` | `net10.0-windows` (WinExe) | Application entry point, composition root (`ServiceRegistration`), shell window, views, view models, navigation, theme application, live monitor. |
| `avgstef.UnitTests` | `net10.0-windows` | Fast tests with fakes; never touch the real system. |
| `avgstef.IntegrationTests` | `net10.0-windows` | Read-only tests against real Windows APIs and the real DI container. |

## Key patterns

**MVVM.** Views are XAML with no logic beyond window chrome. View models derive from
`CommunityToolkit.Mvvm.ComponentModel.ObservableObject` and expose `RelayCommand` / `AsyncRelayCommand`.
Properties are written by hand (no source generators) for clarity and debuggability.

**Dependency injection.** `Microsoft.Extensions.DependencyInjection`, configured in
`avgstef.App/Composition/ServiceRegistration.cs` with `ValidateOnBuild = true`, so a missing registration fails
at startup (and in the integration tests) rather than at first use.

**Navigation.** `NavigationService` looks up a module in the catalog, asks `IPageViewModelFactory` for its page view
model and calls `IPageLifecycle.OnNavigatedFrom/To`. Implicit `DataTemplate`s in `App.xaml` map page view models to
views; `TransitionContentControl` animates page changes. Modules that are not built yet resolve to
`PlannedModuleViewModel`, which states this plainly and has no actions.

**Threading.** Live sampling runs on the thread pool (`Task.Run`) and results are applied on the UI thread.
Events that may come from other threads (settings changes, notifications, activity) are marshalled with
`IUiDispatcher`, which tests replace with an immediate dispatcher.

**Theming.** Accent resources (`Brush.Accent`, `Effect.AccentGlow`, …) are referenced with `DynamicResource`.
`ThemeService` replaces them at application level, so switching the accent in Settings updates the whole UI
immediately.

**Error handling.** `App` registers handlers for dispatcher, task-scheduler and app-domain exceptions. Errors are
logged with full detail and surfaced in the notification center with a readable message. Services return
`OperationResult` failures with the real reason rather than throwing for expected failures (for example, a
cancelled UAC prompt when opening Task Manager).

**Logging.** One JSON object per line, with message template and properties kept as separate fields. The minimum
level is controlled at runtime by `LogLevelSwitch` from Settings. Logging failures never crash the app.

**Honesty rules in code.** CPU and network rates return `null` until two samples exist; the UI shows *Measuring…*.
Battery state distinguishes *not present* from *unknown*. Compatibility is decided from the build number, not the
registry product name (which says "Windows 10" on Windows 11).

## Adding a module (from Phase 2 on)

1. Implement services against interfaces in `avgstef.Core` and Windows code in `avgstef.WindowsIntegration`.
2. Add the module's view model and view in `avgstef.App` (or in `avgstef.Modules` for larger modules).
3. Register services and the page view model in `ServiceRegistration`.
4. Map the module id to the page in `PageViewModelFactory`, add a `DataTemplate` in `App.xaml`.
5. Change the module's availability to `Available` in `ModuleCatalog`.
6. Add unit tests with fakes and, where safe, read-only integration tests.
