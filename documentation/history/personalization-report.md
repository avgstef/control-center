# Redesign and personalization report

## What changed

### Pages look like the home hub
Every page except Home now opens with a **page hero** drawn by the shell:
- A glowing orb with the module icon, ringed by a slowly turning dashed circle.
- A personal greeting, the module title and its summary.
- **Live stat pills.** Their values come from the page view model, through `IHasHeroStats`.
  - Overview: health, CPU, memory, uptime.
  - Monitor: CPU, memory, GPUs, disks.
  - Software: WinGet, installed, updates, catalog.
  - Optimization: applied, undoable, selected, mode.
  - Debloat: suggested, protected, removed, selected.
  - Recovery: restore point, backups, undoable tweaks, removed apps.
  - Settings: look, accent, scale, motion.
  - Planned pages: status, phase, features.
- **Related modules** as bubbles on a flowing dotted connector. One click opens them. The links are defined in `ModuleRelations`.

### Personalize avgstef (Settings)
- **Looks**: seven one-click presets (Neon Night, Cyber Ice, Synthwave, Royal, Forest, Ember, Stealth).
- **Accent**: eight colours, plus any custom `#RRGGBB`. A custom accent gets a matching second colour automatically.
- **Surface**: Midnight, Graphite, OLED black, Aurora.
- **Glow**, **corners**, **interface size** (90–125 %), **motion speed**, **animations on/off**.
- **Dock** at the bottom or on the left side, and a **background pattern** (dots or grid).
- **Home hub connectors** on/off.
- **Your name**: used in greetings on Home and in every page hero.

Look changes preview instantly and save themselves after a short pause. Saving the look never saves unrelated edits still pending on the page; those still use **Save changes**. **Reset look** returns to Neon Night.

## How it works
- `AppSettings` has new appearance fields. `AppSettingsValidator` repairs unknown values, bad colours, out-of-range scale and unsafe names.
- `ThemeService` replaces application resources at runtime:
  - accent brushes and glow,
  - surface brushes,
  - `Radius.*` corner radii,
  - `Ambient.*` glow strength,
  - `Brush.Pattern`.
- Views reference these with `DynamicResource`, so changes are instant and cost nothing while idle.
- `AppearanceState` carries the layout settings (scale, dock side, connectors, name) to the window and the home hub.
- `MotionSettings.SpeedFactor` scales every animation. The orb ring runs at 20 fps and stops when the page unloads.

## Verification
- New unit tests cover:
  - appearance validation and presets,
  - colour maths,
  - the theme's layout state,
  - the hero (home has none; related modules; planned status; stats; greeting name),
  - live preview and auto-save in Settings.
- XAML well-formedness and resource-key checks pass.
- This change set still has to be built and run on Windows: `scripts\build.ps1`, then `dotnet test`.
