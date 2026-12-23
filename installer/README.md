# avgstef installer

avgstef ships two ways:

1. **Portable**: `artifacts\publish\win-x64\avgstef.exe`, a single self-contained file that needs no .NET runtime. Copy it anywhere and run it.
2. **Installer**: `artifacts\installer\avgstef-setup-<version>.exe`, built from [`avgstef.iss`](avgstef.iss) with Inno Setup 6.

## Building

```powershell
winget install JRSoftware.InnoSetup      # once
.\scripts\publish.ps1 -Installer
```

## What the installer does

- Installs for all users to Program Files and asks for administrator rights once. Only there can Windows start avgstef with the rights that fans, power and clocks need after a restart. The wizard still offers "for me only".
- Replaces an older installation for one user. Settings, logs, backups and profiles stay.
- Creates a Start menu shortcut, optionally a desktop shortcut, and an uninstaller entry.
- Requires Windows 10 version 2004 (build 19041) or later, x64.
- On uninstall, asks before removing settings, logs, backups and profiles in `%LOCALAPPDATA%\avgstef` and `%APPDATA%\avgstef` (the default is to keep them).

## Code signing

Unsigned builds work, but Windows SmartScreen warns about them. To sign:

```powershell
.\scripts\publish.ps1 -Installer -CertificateThumbprint <thumbprint of your code-signing certificate>
```

`signtool.exe` from the Windows SDK signs `avgstef.exe` and the installer with SHA-256 and an RFC 3161 timestamp,
then verifies both signatures. The script stops if signing or verification fails.
