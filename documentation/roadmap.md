# Development roadmap

Each phase must build, pass its tests, launch and be verified before the next phase starts.

| Phase | Scope | Status |
|---|---|---|
| **1 — Foundation** | Solution and project structure, dependencies, MVVM + DI, application shell, sidebar navigation, visual design system, initial dashboard, logging and configuration infrastructure | **Done**: built and launched on Windows 11 |
| **2 — System detection** | CPU, GPU, memory-module, physical-disk and system/BIOS detection (WMI + registry), Hardware Monitor page, GPU on dashboard, pause sampling when minimized | **Done** |
| **3 — Software manager** | SQLite history store, WinGet integration, installed software detection, search and install, uninstall, updates, install queue and history | **Done** |
| **4 — Optimization and debloating** | Safe/Balanced/Aggressive presets, individual tweaks with current/proposed values and risk, debloat presets, change previews, safety checks, rollback infrastructure | **Done** |
| **5 — Recovery** | Restore point integration, registry backups, driver backups, configuration snapshots, recovery dashboard | **Written; verification pending** (see [phase-5-report.md](phase-5-report.md)) |
| **6 — Personalization** | Windows theme, taskbar, Start, Explorer, desktop icons, wallpaper, profiles with review/export/validated import, undo | **Written; verification pending** (see [phase-6-report.md](phase-6-report.md)) |
| **7 — Updates and monitoring** | Update Center (apps, Windows, drivers), pinning, schedules, maintenance window, GPU load, sensor library evaluation, drive counters, history ranges, alerts, Drivers module | **Written; verification pending** (see [phase-7-report.md](phase-7-report.md)) |
| **8 — Maintenance and finalization** | Cleanup, Recycle Bin, startup apps, large files, storage, reminders, error-handling review, installer, code signing, docs, SF Pro font, polish | **Written; verification pending** (see [phase-8-report.md](phase-8-report.md)) |

## Cross-cutting rules for every phase

- Request administrator rights only when an operation needs them, and never silently.
- Detect current state, explain the change and its risks, save originals, ask for confirmation, apply, verify, record.
- Never disable Defender, the Firewall or Windows Update as an optimization; never force a restart.
- Never execute commands from imported configuration without explicit review and approval.
- Never report success that was not verified; never show invented hardware readings.
- Mark unimplemented features as planned; no buttons that do nothing.
