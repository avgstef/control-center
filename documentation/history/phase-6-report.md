# Phase 6 report: Personalization

## Delivered
- **Personalization module** with 20 Windows options in five groups (Theme, Taskbar, Start, File Explorer, Desktop).
  Options newer than the running Windows build are hidden. All options are per-user values that Windows Settings itself uses.
- **Safe apply.** Each change:
  - is written, then read back to verify it;
  - is put back automatically if Windows refuses or ignores it;
  - is preceded by a saved "before" state, so **Undo last change** can restore it;
  - is announced to Windows so most changes appear without a restart. The ones that need Explorer show a Restart Explorer banner, and avgstef never restarts Explorer by itself.
- **Wallpaper:** shows the current wallpaper and lets you choose a new one. Only existing local image files are accepted.
- **Profiles:**
  - Five built-in looks, plus saving your current look.
  - Export to a file, and import with validation (size limit, format marker, schema version, known ids only).
  - Applying a profile always lists the exact changes for you to confirm first. Profiles hold data only, never commands.
- **Live hero stats:** Windows mode, taskbar, the number of settings changed from the default, and the profile count.

## Safety notes
- Nothing machine-wide, nothing security-related. Transparency and file extensions stay in Optimization, so the same registry value is never managed by two modules.
- Some Windows 11 builds protect the Widgets setting. avgstef then reports that Windows refused the change, and changes nothing.

## Verification
- Unit tests (`PersonalizationServiceTests`) cover:
  - defaults and custom values;
  - apply/verify/broadcast and undo;
  - refused and silently ignored writes;
  - Explorer-restart flagging and filtering by build;
  - wallpaper validation;
  - import validation (unknown options, bad values, network wallpaper paths, wrong format, newer schema, invalid JSON, oversized files);
  - profile save/list/delete and comparing a profile with the current settings;
  - catalog integrity.
- **Pending:** build and run on Windows.
