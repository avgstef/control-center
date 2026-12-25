# Phase 8 report: Maintenance and finalization

## Delivered
- **Maintenance**
  - **Cleanup** with a scan first. It covers:
    - your Temp folder and the Windows Temp folder (both only for files older than a day);
    - thumbnail cache, DirectX shader cache, crash dumps and error reports;
    - browser caches for Edge, Chrome and Firefox, only while that browser is closed;
    - the Recycle Bin, which is never pre-selected.

    Deletion re-checks every file: it must still exist, still be old enough and still be inside its folder. Links are never followed, locked files are skipped, and freed space is counted per file actually removed.
  - **Startup apps:** Run keys and Startup folders, turned on or off through Task Manager's StartupApproved flags. Nothing is deleted.
  - **Large files:** the biggest files of 100 MB or more in a folder you choose. You can show a file in its folder or move it to the Recycle Bin after confirming.
  - **Storage overview,** with shortcuts to Storage Sense and Disk Cleanup for Windows' own system cleanup.
  - **Cleanup reminders** (weekly or monthly). avgstef never cleans on its own.
- **Font:** the interface uses SF Pro when it is installed, and falls back to Segoe UI otherwise. Settings → Personalize has Auto / San Francisco / Segoe UI. Apple's licence does not allow bundling SF Pro, so avgstef does not include it.
- **Finalization**
  - **Installer:** an Inno Setup script (`installer/avgstef.iss`). Per-user by default, all users optional; on uninstall it asks before removing user data.
  - **Publishing:** `scripts/publish.ps1 -Installer -CertificateThumbprint …` builds, signs (SHA-256 with timestamp) and verifies both files.
  - **Error-handling review:**
    - Windows Update thread failures always reach the caller.
    - Timer callbacks for scheduled checks and reminders never throw.
    - WMI failures are wrapped with Windows' message.
  - **Performance:**
    - The theme is only re-applied when the look actually changes, not on every settings save.
    - GPU sampling runs only while the Monitor page is open.
    - Long lists are virtualized.
  - Version 1.0.0-rc1. All 12 modules are available, and the planned-module page remains for future modules.

## Verification
- Unit tests cover:
  - cleanup minimum age;
  - deleting only scanned files, and skipping files changed after the scan;
  - browser blocking and refusing drive roots;
  - the folder-inside check;
  - large-file ordering;
  - startup approval flags and command parsing.
- **Pending:** build, run and walk through `testing-checklist.md` on Windows.
