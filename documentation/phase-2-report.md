# Phase 2 completion report: System detection

## Status

Written and checked by hand; **build, tests and launch on Windows still pending** (same process as Phase 1).

## What was implemented

- **Hardware inventory** (`IHardwareInventoryProvider` → `WindowsHardwareInventoryProvider`): processor details,
  graphics adapters with true VRAM from the registry, memory modules, physical disks (type, interface, health),
  system manufacturer/model, BIOS version, Windows install date and last boot. Read-only. Each section fails
  independently with a visible warning.
- **Hardware Monitor page** (module now *Available*): inventory cards, live CPU and memory graphs, Refresh,
  honest "not available" card for temperatures and fans.
- **Dashboard:** detected graphics adapter in the hero card, *Hardware details* button; the "not measured yet"
  list now shows GPU load and temperatures as Phase 7.
- **InventoryService:** collects once per session in the background, shared by all pages, retried after failures.
- **Window:** opens at 1366 × 768 (shrunk to the screen's usable area on smaller displays), minimum 1024 × 640, resizable.
- **Lower resource use:** live sampling stops while the window is minimized and resumes on restore; WMI runs only
  once per session unless you press Refresh.

## Files

New: `Core/SystemInfo/HardwareInventory.cs`, `WindowsIntegration/SystemInfo/WindowsHardwareInventoryProvider.cs`,
`App/Services/InventoryService.cs`, `App/ViewModels/HardwareMonitorViewModel.cs`, `App/Views/HardwareMonitorView.xaml(.cs)`,
`tests/avgstef.UnitTests/App/HardwareMonitorTests.cs`, this report.
Changed: module catalog, DI registration, page factory, `App.xaml`, `MainWindow`, `LiveMonitorService`, dashboard,
tests, docs. New package: `System.Management` 10.0.0.

## Tests

Unit tests added for inventory display, failure display, caching/retry, storage code mapping, firmware placeholders,
dashboard GPU summary and navigation, pause/resume. One read-only WMI integration test added.

## Known limitations

- No GPU load, temperatures or fan speeds (Phase 7).
- Disk health is Windows' summary status, not SMART attributes.
- In some virtual machines `MSFT_PhysicalDisk` returns nothing; the integration test expecting disks will then fail.

## Redesign (requested after Phase 2)

- Electric cyan with violet is the default theme. Settings files from schema 1 are moved to cyan once (schema 2).
- Sidebar replaced by a **home hub** (central device + module bubbles with flowing connectors) and a **floating dock**.
- The old Dashboard is now **Overview**; its "not measured yet" cards became a single row of chips.
- New `Motion` behaviours (entrance, hover scale, flowing dashes) and richer page transitions; all respect the
  Animations setting.
- Navy-tinted palette to match the reference image.

## Next phase

Phase 3: Software Manager (WinGet), with SQLite for installation history.
