# Phase 5 completion report: Recovery

## Status

Written and checked by hand; **build, tests and launch on Windows pending**.

## Also in this update

- **App icons in the catalog**: fetched from each publisher's official website (icon declared in the page, then
  apple-touch-icon and favicon), HTTPS only, at most 512 KB, PNG/ICO/JPEG/GIF verified by signature, cached for 30 days in
  `%LOCALAPPDATA%\avgstef\cache\icons`. Letter tiles remain for apps without a usable icon. Can be turned off in
  Settings → Privacy & safety. No logos are bundled with avgstef.

## What was implemented

- `IRestorePointService` → `WmiRestorePointService`: list, create, verify the new point exists, honest 24-hour limit message.
- `ChangeSafetyService`: optional restore point before Optimization and Debloating changes; outcome shown and logged.
- `RecoveryService` (`avgstef.Modules/Recovery`): registry export/import, driver export/add, configuration snapshots,
  restore planning and execution through `TweakEngine`, backup listing and safe deletion.
- **Recovery page**: restore point status and actions, "what avgstef can undo" overview with links, backup actions,
  backup list with Restore / Show / Delete, administrator banner.
- Settings: "Download app icons", "Create a restore point before system changes".

## Tests

Registry backup (only existing keys, listing, nothing-to-export), driver backup (admin, verification, failure keeps
earlier backups), snapshot plan and restore (undo tweak, restore settings), outside-change reporting, safe deletion,
safety service (enabled/elevated/skipped), icon link parsing and image signature checks, catalog icon assignment.

## Known limitations

- Restoring a restore point is done in Windows' System Restore (it restarts the PC), not inside avgstef.
- Registry restore adds saved values back; it does not delete values created after the backup.
- Driver backup includes third-party drivers only (what pnputil exports); inbox Windows drivers are not needed.
- Some publisher sites do not offer a raster icon; those apps keep their letter tile.

## Next phase

Phase 6: Personalization: appearance settings, personalization profiles, import/export, restore appearance.
