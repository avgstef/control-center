# Phase 3 completion report: Software Manager

## Status

Written and checked by hand; **build, tests and launch on Windows pending**.

## What was implemented

- **WinGet integration** (`IWinGetClient` → `WinGetClient` over `ProcessRunner`): search, list installed, list updates,
  install, uninstall, update, installed-check. Arguments are passed individually (no shell), source agreements accepted,
  interactivity disabled. Known exit codes are translated; unknown ones are shown as hex.
- **Table parser** that reads columns from the header row, so it works with localized WinGet output (e.g. Hungarian),
  strips spinners and colour codes, and ignores footers.
- **Queue** (`SoftwareQueueService`): one operation at a time, live output, cancel (kills the WinGet process tree),
  duplicate requests merged, independent verification, results to SQLite history, activity log and notifications.
- **History** in SQLite (`%APPDATA%\avgstef\avgstef.db`, table `software_operations`).
- **Software Manager page** with Discover, Installed, Updates and Queue & history tabs; multi-select install/update;
  virtualized lists.
- **In-app confirmation dialog** used before every change (destructive styling for uninstall).
- **Hub fix:** module labels can no longer overlap (wider arc, phase badge on the bubble, test that checks every pair).
- Safe link opener (`OpenUri`) limited to https and Microsoft Store links.

New packages: `Microsoft.Data.Sqlite` 10.0.0.

## Tests

Parser (aligned, localized, footer, empty), verifier, argument building, query injection safety, error mapping,
queue ordering/merging/cancellation/verification, view model flows (missing WinGet, confirm/decline, filter),
SQLite round trip, converter. Read-only integration test that lists installed software when WinGet is present.

## Known limitations

- WinGet's text output is parsed; very unusual characters in names can shift columns. The structured WinGet COM API
  may replace this later.
- Installer progress depends on what WinGet prints; some installers show only the download bar.
- Collections, import/export, custom/portable apps and recommendations are not in this phase.

## Next phase

Phase 4: Optimization and Debloating, with change previews, safety checks and rollback.
