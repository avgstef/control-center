# Configuration format

## settings.json

Location: `%LOCALAPPDATA%\avgstef\settings.json`. UTF-8 JSON, camelCase property names, enums as strings.
Comments and trailing commas are tolerated when reading.

```json
{
  "schemaVersion": 1,
  "accent": "Orange",
  "enableAnimations": true,
  "monitoringRefreshSeconds": 2,
  "minimumLogLevel": "Information",
  "showInformationalNotifications": true,
  "logRetentionDays": 14
}
```

| Property | Type | Allowed values | Default |
|---|---|---|---|
| `schemaVersion` | integer | `1` | `1` |
| `accent` | string | `Orange`, `Cyan` | `Orange` |
| `enableAnimations` | boolean | | `true` |
| `monitoringRefreshSeconds` | integer | 1–10 | `2` |
| `minimumLogLevel` | string | `Debug`, `Information`, `Warning`, `Error` | `Information` |
| `showInformationalNotifications` | boolean | | `true` |
| `logRetentionDays` | integer | 1–365 | `14` |
| `showGameFootage`, `downloadAppIcons`, `checkForNewVersion` | boolean | | `true` |
| `updateCheckIntervalHours` | integer | `0` turns the check of your apps off | `24` |
| `startWithWindows`, `startMinimized` | boolean | | `false`, `true` |

### How the file is read

| Situation | What avgstef does |
|---|---|
| File missing | Writes defaults and shows a welcome notification. |
| Property missing | Uses that property's default. |
| Value out of range or unknown enum number | Corrects it, saves the corrected file, and shows which values were corrected. |
| Not valid JSON, or an unknown enum name | Moves the file to `settings.corrupt-YYYYMMDD-HHMMSS.json`, writes defaults, and tells you where the backup is. |
| Written by a newer avgstef (`schemaVersion` > 1) | Reads what it understands and leaves the file unchanged until you save. |
| File locked or access denied | Uses defaults in memory and reports an error; nothing is overwritten. |

Writes are atomic: avgstef writes `settings.json.tmp` and then renames it over the original, so a crash cannot
leave a half-written file.

## Log files

Location: `%LOCALAPPDATA%\avgstef\logs\avgstef-YYYYMMDD.log`. One JSON object per line:

```json
{"timestamp":"2026-12-10T19:55:02.114+01:00","level":"Information","category":"avgstef.Infrastructure.Configuration.JsonSettingsService","message":"Loaded settings from C:\\Users\\me\\AppData\\Local\\avgstef\\settings.json","template":"Loaded settings from {SettingsPath}","properties":{"SettingsPath":"C:\\Users\\me\\AppData\\Local\\avgstef\\settings.json"}}
```

| Field | Present | Meaning |
|---|---|---|
| `timestamp` | always | Local time with offset |
| `level` | always | `Trace` … `Critical` |
| `category` | always | Source class |
| `eventId`, `eventName` | when set | |
| `message` | always | Rendered message |
| `template` | structured messages | Message template |
| `properties` | structured messages | Template values (numbers and booleans stay typed) |
| `exception` | on errors | `type`, `message`, `details` (full stack trace) |

The files can be opened while avgstef runs. Logs never leave the PC.

## Profiles (Phase 2+)

JSON profile files (Gaming PC, Workstation, Developer PC, Everyday PC, Minimal Windows, Custom) will live in
`%APPDATA%\avgstef\profiles`. Their format will be documented here when introduced. Imported profiles will be
validated against a schema, and avgstef will never run commands simply because they appear in an imported file.

## Settings added in 1.0 (Phases 6–8 and personalization)

| Key | Default | Meaning |
|---|---|---|
| `font` | `Auto` | `Auto` / `SanFrancisco` (SF Pro when installed) or `Segoe` |
| `updateCheckIntervalHours` | `24` | 0 (off), 6, 12, 24 or 168 |
| `includeWindowsUpdateInChecks` | `false` | Also query Windows Update (read-only) during scheduled checks |
| `softwareUpdateMode` | `Notify` | `Notify` or `InstallInWindow` |
| `maintenanceWindowStartHour` / `maintenanceWindowEndHour` | `12` / `14` | Hours 0–23; the window may wrap past midnight |
| `pinnedPackageIds` | `[]` | WinGet ids never updated automatically or by "Update all" |
| `lastUpdateCheck`, `lastCleanup` | `null` | State written by avgstef |
| `alertsEnabled` | `true` | CPU, memory and low-disk alerts |
| `cpuAlertPercent` / `memoryAlertPercent` | `90` / `90` | 50–100 |
| `lowDiskAlertPercent` | `10` | 1–50 |
| `cleanupReminderDays` | `30` | 0 (off), 7, 14 or 30 |

Out-of-range values are reset with a note in the log, the same as for older settings. Personalization profiles are
stored separately as JSON in `%APPDATA%\avgstef\profiles` (format `avgstef.personalization`, schema 1).
