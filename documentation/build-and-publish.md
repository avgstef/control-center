# Installation and build instructions

## Install (users)

1. Run `avgstef-setup-<version>.exe`. It installs to `C:\Program Files\avgstef` for all users and asks for administrator
   rights once. An older installation for one user is replaced; settings and backups stay.
2. To try avgstef without installing it, start `avgstef.exe` from any folder. Fans and clocks then cannot come back by
   themselves after a restart, because Windows may only start programs from a protected folder with administrator rights.

The files are not signed yet, so Windows SmartScreen can warn. `SHA256SUMS.txt` in the release holds their fingerprints, and
`gh attestation verify avgstef.exe --repo avgstef/control-center` proves that GitHub built them from this source.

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
| Microsoft.Data.Sqlite 10.0.0 | Infrastructure | History and undo |
| LibreHardwareMonitorLib 0.9.6 | WindowsIntegration | Fans and temperatures |
| System.Management | WindowsIntegration | Windows' own hardware and restore point data |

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

Output: `artifacts\publish\win-x64\avgstef.exe`, self-contained and compressed, with its native libraries beside it. They are
not packed into the file, because Windows would unpack them into a temporary folder that every program can write to. Trimming is disabled because WPF does not support it.

`-p:Tours=true` adds the tours that photograph and film every page for the tests and the videos. The build on GitHub uses
it; the avgstef that people download is made without it.

## Release

1. Set the version in `Directory.Build.props` and `installer/avgstef.iss`, and describe it in `CHANGELOG.md`.
2. Run the [hardware test](hardware-test.md) with the build from GitHub.
3. Push a tag such as `v2.3.0`. `.github/workflows/release.yml` builds, tests, makes the setup, writes the fingerprints and a
   proof of origin, and creates a **draft** release. A failed test or a wrong tag stops it.
4. Read the draft on GitHub and publish it. From then on avgstef tells its users.

## Release a version

1. Set the version in `Directory.Build.props` and `installer/avgstef.iss`, and write its part in `CHANGELOG.md`.
2. Wait until **Build** and **Release** are green for `main`.
3. On GitHub, open **Releases, Draft a new release**, enter the new tag `v<version>` for `main`, tick **Set as a pre-release**
   and publish it.
4. The job **Release** builds and tests that version, adds the files, the fingerprints and the text from the changelog, and
   makes it the latest one. If anything fails, it stays an empty pre-release.

## Signing

Nothing is signed yet. Who may sign what is written in the [code signing policy](code-signing-policy.md). Two ways are possible.

**[SignPath Foundation](https://signpath.org/terms)** signs open source projects for free. `release.yml` is ready for it: it signs
the program, its own libraries and the uninstaller, packs the setup, and signs the setup. On a branch the same order runs with a
throwaway certificate, so a mistake shows before a release. After SignPath has accepted avgstef, its owner does this once:

1. SignPath: add the trusted build system **GitHub.com** to the project and install the SignPath GitHub App for this repository.
2. SignPath: create the artifact configurations `program` and `setup` from [installer/signpath](../installer/signpath).
3. GitHub, Settings, Secrets and variables, Actions: the variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT` and
   `SIGNPATH_POLICY`, and the secret `SIGNPATH_API_TOKEN`.
4. Push a version tag. The job waits twice, up to two and a half hours each, until the signing request is approved on SignPath.

**An own certificate** in the certificate store: `.\scripts\publish.ps1 -Installer -CertificateThumbprint <hash>`.

Never put a certificate or its password into this repository.
