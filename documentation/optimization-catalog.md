# Optimization catalog

avgstef has **105 tweaks in 17 categories**: 53 standard tweaks and 52 expert tweaks. It also has 8 one-time actions.

Every tweak:
- shows exactly what it changes, the current value and the Windows default;
- saves the original value before changing anything;
- is read back to check it took effect, and puts everything back if not;
- can be undone with one click.

Service tweaks only touch services that are installed, and never create a service entry.

## Presets

| Preset | What it selects |
|---|---|
| **Power Saver** | Fewer background apps, services and visual effects; privacy and ad tweaks. Never anything that costs battery. |
| **Balanced** | Privacy, fewer ads and suggestions, telemetry tasks off, small speed-ups with no real downside. |
| **Gaming** | Balanced, plus scheduling, GPU, network, input and power-throttling tweaks. |
| **Extreme Performance** | Gaming, plus tweaks that cost features or battery (hibernation, USB suspend, extra services, error reporting). |

Presets never select expert tweaks or tweaks marked **manual only**.

## Expert tweaks

Expert tweaks are hidden until you turn on **Show expert tweaks** on the Optimization page. Each one:
- has an amber caution next to it saying what can go wrong;
- is never ticked by a preset or by "Select shown";
- lists its caution again in the confirmation dialog;
- is backed up and verified, and can be undone, like every other tweak.

| Category | Expert tweaks |
|---|---|
| CPU & scheduling | MMCSS latency-sensitive games, distribute timers, real-time driver thread priority (USB/NDIS/NVIDIA), csrss priority, IRQ priority* |
| Boot & timers | Dynamic tick off; HPET removed / platform tick (bcdedit) |
| Power | Ultimate Performance plan (copy, activate, undo removes it), minimum processor state 100%, core parking off, idle scaling/throttle states, active cooling, no sleep, power event processor off, latency tolerance and timer coalescing values*, USB device power saving off |
| GPU & graphics | MSI mode for the graphics card, NVIDIA latency values, NVIDIA preemption off, NVIDIA telemetry and update tasks off, AMD power gating/ULPS off, AMD thermal throttling off, IOMMU contiguous mapping* |
| Memory & storage | Memory compression off, page combining off, large system cache, kernel kept in RAM, Prefetch/Superfetch off, grouped svchost services, NTFS memory and MFT zone |
| Network | Nagle off on every adapter, bufferbloat fix (CTCP + normal auto-tuning), DNS cache tuning |
| Input | Smaller mouse/keyboard queues |
| Gaming | Games FPS flags* |
| Scheduled tasks | Disk/power diagnostics, Family Safety, time sync, cloud setup tasks |
| Privacy | Diagnostic event loggers (autologgers) |
| Security | VBS/HVCI off, Spectre/Meltdown mitigations off, CFG/SEHOP/ASLR off, kernel object protection relaxed, TSX allowed, SmartScreen off, Defender and TPM loggers off |
| Windows Update | Automatic updates off (policy), Windows Update blocked (services and Store task), automatic maintenance off |

\* No measurable effect has been documented. These are included because your scripts set them, and their caution says so.

### How they were made to work
- **GPU driver values** are written to your graphics card's own driver key, found by its provider name (NVIDIA or AMD). The scripts wrote to `\0000`, which is not always the GPU.
- **Nagle tweaks** are written to each network adapter's own key, which is where Windows reads them. The scripts wrote to the parent `Interfaces` key.
- **MSI mode** is only turned on for display adapters that already list MSI support.
- **bcdedit, powercfg, scheduled tasks, Memory Manager and netsh** run through Windows' own tools from System32. They use fixed arguments that avgstef checks, and each saves the previous value so it can be undone.
- **The Windows Update Blocker** is done natively (services and the Store task) instead of with the external exe.

## One-time actions

These are under **Show expert tweaks**. They have no on/off state, so each says how to reverse it.

| Action | Reverse with |
|---|---|
| Flush the DNS cache | Not needed |
| Reset Winsock (restart needed) | Reinstall VPN/proxy software if needed |
| Restore default power plans | Not needed |
| Remove the stock power plans (the active plan is kept) | Restore default power plans |
| Clear app execution options (a `.reg` backup is saved first) | Restore app execution options |
| Uninstall Microsoft Edge (official uninstaller, WebView2 kept) | Reinstall Microsoft Edge (opens Microsoft's page) |

## What is still not imported

| From the scripts | Why |
|---|---|
| Downloading the resource pack from a Discord link; anything named EXM; the EXM power plan file and NVIDIA Profile Inspector profile | You asked for no EXM items. These files are not available, and avgstef never downloads and runs third-party binaries. |
| Binary AMD values (Main3D, FlipQueueSize, ShaderCache, TFQ, HDCP ProtectionControl) | They are tied to one specific display path (`DisplayPath_4\EDID_…`) and binary encoding; written to another PC they do nothing or break HDCP playback. |
| `bcdedit /set numproc` | Already Windows' default (all processors). |
| `fsutil disabledeletenotify 0` / `encryptpagingfile 0` | Already Windows' defaults (TRIM on, paging file not encrypted). |
| `netsh int tcp set global chimney=enabled` | TCP Chimney was removed from Windows 10 1709 and later; the command fails. |
| Deleting the whole Microsoft Edge folder with `rd /s /q` | Replaced by Microsoft's official uninstaller, which keeps WebView2 so other apps still work. |
| Turning off Windows Defender or the Windows Firewall | Never done by avgstef (your original spec). |
