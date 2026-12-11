# Phase 4 completion report: Optimization and Debloating

## Status

Written and checked by hand; **build, tests and launch on Windows pending**.

## Also in this update

- Neon orange is the default accent again (settings schema 3 moves existing files to orange once).
- Discover now opens on a catalog of 48 popular apps in 9 categories, with category filters, multi-select install and
  "Installed" marks. Searching shows WinGet results; "Back to popular apps" returns to the catalog.

## What was implemented

- **Tweak engine** (`avgstef.Modules/Optimization`): status detection, original-value backups in SQLite,
  write, read-back verification, automatic restore on partial failure, per-tweak undo including deleting created keys.
- **16 tweaks** across Safe, Balanced and Aggressive, each with description, benefit, drawbacks, risk, effect timing,
  exact registry paths, current, proposed and Windows default values.
- **Optimization page**: presets that only select, Details for every tweak, review-and-apply with confirmation,
  Undo, Restart Explorer (confirmed), Restart as administrator (explicit UAC).
- **Debloat service** (`avgstef.Modules/Debloat`): analysis with protection rules and reverse-dependency checks,
  presets, verified removal, removal journal, restore by re-registering the manifest.
- **Debloating page**: recommended / other / protected sections, presets, review-and-remove with destructive
  confirmation and progress, removed-apps list with Restore.
- **Change journal** (`SqliteChangeJournal`): `tweak_backups` and `app_removals` tables in `avgstef.db`.
- **Windows integration**: 64-bit registry access, PowerShell Appx manager using fixed scripts via `-EncodedCommand`
  with validated names and quoted paths, Explorer restart limited to the user's own session.

## Tests

Tweak catalog sanity (documentation, uniqueness, no security keys), engine apply/undo/re-apply/partial failure/
ignored write/admin/unsupported/no-backup, debloat protection/dependencies/presets/removal/failure/restore,
Appx JSON parsing, quoting and name validation, journal round trip, Optimization view model flow, popular catalog.
Read-only integration tests for real registry reads and Store app listing.

## Known limitations

- Restore points are not created yet (Phase 5). Tweaks have their own undo; removed apps can be restored or reinstalled.
- Debloating covers Store apps for the current user, not optional Windows features or provisioned packages for new users.
- Service and scheduled-task tweaks are not included; avgstef only ships tweaks with clear, reversible effects.
- Popular app ids are WinGet ids at the time of writing; a renamed package fails visibly ("No matching package").

## Next phase

Phase 5: Recovery: restore points, registry and driver backups, configuration snapshots, recovery dashboard.
