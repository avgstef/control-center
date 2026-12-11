# Installation and build instructions

## Install (users)

Phase 1 ships as a single self-contained executable; there is no installer yet (planned for Phase 8).

1. Get `avgstef.exe` (from `artifacts\publish\win-x64\` after publishing, or from a release).
2. Put it anywhere, e.g. `C:\Program Files\avgstef\avgstef.exe` (the future installer's default location).
3. Run it. No .NET installation and no administrator rights are needed.

Windows SmartScreen may warn about an unsigned executable. Code signing is planned with the installer.

## Build (developers)

### Prerequisites

- Windows 10 2004+ or Windows 11, x64
- .NET 10 SDK 10.0.100 or newer (`winget install Microsoft.DotNet.SDK.10`)
- Optional: Visual Studio 2022 17.14+ with the ".NET desktop development" workload, or JetBrains Rider

`global.json` pins the SDK to 10.0.x (any newer feature band is accepted).

### Commands

```powershell
.\scripts\build.ps1                         # restore + Release build + unit + integration tests
.\scripts\build.ps1 -Configuration Debug    # Debug build
.\scripts\build.ps1 -SkipIntegration        # unit tests only
dotnet run --project src\avgstef.App        # run from source
```

All NuGet versions are managed centrally in `Directory.Packages.props`.

| Package | Used by | Purpose |
|---|---|---|
| CommunityToolkit.Mvvm 8.4.0 | App | `ObservableObject`, commands |
| Microsoft.Extensions.DependencyInjection 10.0.0 | App | Composition root |
| Microsoft.Extensions.Logging 10.0.0 / .Abstractions | App, Infrastructure, WindowsIntegration | Logging pipeline |
| xunit 2.9.3, xunit.runner.visualstudio 3.0.2, Microsoft.NET.Test.Sdk 17.12.0 | tests | Testing |

SQLite (`Microsoft.Data.Sqlite`) and a hardware sensor library (LibreHardwareMonitor or an alternative) are added in the
phases that need them, not before.

### Tests

```powershell
dotnet test tests\avgstef.UnitTests
dotnet test tests\avgstef.IntegrationTests
```

Unit tests use fakes and never touch the system. Integration tests read real system information and build the real
DI container; they write only to temporary folders. Tests that change the system will always require explicit opt-in.

## Publish

```powershell
.\scripts\publish.ps1
```

Equivalent to:

```powershell
dotnet publish src\avgstef.App -c Release -r win-x64 --self-contained true -p:PublishProfile=win-x64
```

Output: `artifacts\publish\win-x64\avgstef.exe`, a self-contained single file with native libraries embedded and
compression enabled. Trimming is disabled because WPF does not support it.
