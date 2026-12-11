# Phase 7 report: Updates, drivers and monitoring

## Delivered
- **Update Center**
  - **App updates (WinGet):** select individual apps, update selected, update all except pinned, and pin per app. Updates go through the verified queue.
  - **Windows Update:** pending updates are listed from the Windows Update Agent. This is read-only, on its own STA thread, with a 5-minute timeout. Security and driver updates are marked, and a pending restart is shown. History lists the last 60 entries.
  - **Schedule:** check every 6 h, 12 h, daily, weekly, or never, optionally including Windows Update. Notifications report new updates.
  - **Maintenance window:** optional automatic app updates inside the window, only while avgstef is open, on mains power, and never for pinned apps.
- **Drivers**
  - Every driver with class, provider, version, date, signature, INF and IDs. Search, class filters and a details pane.
  - Problem devices with plain-language Device Manager codes.
  - Driver updates from Windows Update only.
  - Driver backup (administrator).
- **Hardware Monitor**
  - GPU 3D load from Windows' GPU performance counters, measured only while the page is open.
  - Graph ranges of 1 min, 5 min, 15 min and 1 h: an hour of history is kept and averaged down to at most 120 points.
  - Drive counters from Windows' storage stack: temperature, wear, power-on hours and read errors.
- **Alerts:** sustained high CPU or memory (60 s) and low free disk space, each with a cooldown. Thresholds are set in Settings.

## Sensor library evaluation
LibreHardwareMonitor and similar libraries read CPU/GPU temperatures and fans through a kernel driver (WinRing0 or derivatives) that Microsoft Defender and anti-cheat software flag as vulnerable. Shipping it would conflict with avgstef's safety rules, so avgstef shows only temperatures Windows exposes safely (drive temperatures) and says so on the page.

## Verification
- Unit tests cover:
  - the schedule maths (due, window across midnight, pins);
  - alert thresholds, cooldown and the alert service;
  - series downsampling;
  - device problem codes, driver age, and GPU counter adapter grouping;
  - drive-counter rows;
  - Update Center checking, pinning, notify-only mode and the maintenance-window install;
  - validation of the new settings.
- **Pending:** build and run on Windows, especially the Windows Update query and WMI driver listing.
