# Optimization catalog

avgstef offers **119 tweaks**: 76 standard tweaks and 43 expert tweaks. It also has 8 one-time actions.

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
| GPU & graphics | MSI mode for the graphics card, NVIDIA latency values, NVIDIA preemption off, NVIDIA telemetry and update tasks off, AMD power gating/ULPS off, IOMMU contiguous mapping* |
| Memory & storage | Memory compression off, page combining off, large system cache, kernel kept in RAM, Prefetch/Superfetch off, grouped svchost services, NTFS memory and MFT zone |
| Network | Nagle off on every adapter, bufferbloat fix (CTCP + normal auto-tuning), DNS cache tuning |
| Input | Smaller mouse/keyboard queues |
| Gaming | Games FPS flags* |
| Scheduled tasks | Disk/power diagnostics, Family Safety, time sync, cloud setup tasks |
| Privacy | Diagnostic event loggers (autologgers) |
| Windows Update | Automatic updates off (policy), automatic maintenance off |

\* No measurable effect has been documented, and their caution says so.

### How they were made to work
- **GPU driver values** are written to your graphics card's own driver key, found by its provider name (NVIDIA or AMD). Many guides write to `\0000`, which is not always the graphics card.
- **Nagle tweaks** are written to each network adapter's own key, which is where Windows reads them. Many guides write to the parent `Interfaces` key, which does nothing.
- **MSI mode** is only turned on for display adapters that already list MSI support.
- **bcdedit, powercfg, scheduled tasks, Memory Manager and netsh** run through Windows' own tools from System32. They use fixed arguments that avgstef checks, and each saves the previous value so it can be undone.

## No longer offered since 2.2

These seven switches take real protection away from a PC, so avgstef stopped offering them. If you turned one on with an
earlier version, the Optimization page shows it first in the list, and **Undo** still restores your original values.

| Switch | Why |
|---|---|
| Turn off virtualization-based security (VBS / HVCI) | Strongest protection against malware in the kernel; FACEIT requires it on more and more PCs |
| Turn off Spectre and Meltdown mitigations | Malicious programs and websites could read data they should never see |
| Turn off kernel exploit protections (CFG, SEHOP, ASLR) | Mistakes in apps and browsers become much easier to attack |
| Relax kernel object protection | Programs could tamper with each other, and nothing gets faster |
| Turn off SmartScreen | No warning about known malicious downloads |
| Allow Intel TSX (until 2.3) | Opens the TAA data leak in Intel processors again, and hardly any program gets faster |
| Turn off Defender and TPM event loggers (until 2.3) | Windows refuses the change, and without these records nobody can find out how malware got in |
| Block Windows Update completely | No security fixes |
| Turn off AMD automatic thermal throttling | The graphics card can overheat |

## Corrected in 2.2

- **Reserve less CPU for background multimedia** writes 10 instead of 0. Microsoft documents that
  [values below 10 are treated as 20](https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service), the default.
  If you applied it before, avgstef shows it as not applied; apply it once more to get the real effect.
- **Raise the priority of games** only sets the scheduling category. The same page documents the other three values as
  not used, or as fixed once the category is high. Undo still restores all four if an earlier version changed them.

## Added in 2.1

| Tweak | Category | What it does |
|---|---|---|
| Stop the Xbox button from opening Game Bar | Gaming | The Xbox button on a controller no longer opens the Game Bar (UseNexusForGameBarEnabled). |
| Keep the game loud during voice chat | Gaming | Stops Windows from turning other sounds down while a call or voice chat is active (Sound > Communications > Do nothing). |
| Stop Edge running in the background | Background apps | Turns off Edge's startup boost and its background mode with Microsoft's own policies. |
| Stop Chrome running in the background | Background apps | Turns off Chrome's background mode with Google's own policy. |
| Turn off services almost nobody uses | Background apps | Disables the Windows Insider, Retail Demo and Fax services. |
| Turn off the search index | Background apps | Disables Windows Search, the service that reads your files to build the index. |
| Turn off Copilot | AI features | Turns off Windows Copilot with Microsoft's own policy (TurnOffWindowsCopilot). |
| Turn off Recall snapshots | AI features | Stops Windows from saving pictures of your screen for Recall (DisableAIDataAnalysis). |
| Stop sharing updates with other PCs | Windows Update | Windows downloads updates only from Microsoft and no longer sends them to other PCs (DODownloadMode 0). |
| No restart for updates while you are signed in | Windows Update | Windows does not restart by itself to finish updates while somebody is signed in. |
| Keep Windows Update away from my drivers | Windows Update | Leaves drivers out of the regular Windows updates (ExcludeWUDriversInQualityUpdate). |
| Remove pictures and news from the search box | Start & search | Turns off search highlights (IsDynamicSearchBoxEnabled). |
| Stop counting which apps you start | Privacy | Windows no longer remembers how often you open each program (Start_TrackProgs). |
| Stop Windows asking for feedback | Privacy | Sets how often Windows asks what you think of it to never. |
| End a frozen app from the taskbar | Windows & UI | Adds “End task” to the right-click menu of apps in the taskbar. |
| Turn off taskbar animations | Windows & UI | Buttons in the taskbar appear and disappear without moving. |
| Show previews and tips faster | Windows & UI | Shortens the time the mouse has to rest on something from 400 to 100 ms (MouseHoverTime). |
| Show the wallpaper in full quality | Windows & UI | Windows stops shrinking JPEG wallpapers to 85% quality (JPEGImportQuality). |
| Turn off the startup sound | Windows & UI | Windows starts without its sound. |
| Skip the welcome animation for new accounts | Windows & UI | New accounts go straight to the desktop instead of “Hi, we're getting things ready”. |
| Show what Windows does while starting and stopping | Troubleshooting | Shows each step instead of “Please wait” (VerboseStatus). |
| Show details on a blue screen | Troubleshooting | Adds the technical values to the crash screen (DisplayParameters). |
| Allow long file paths | Troubleshooting | Lifts the limit of 260 characters for programs that support it (LongPathsEnabled). |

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

| From common tweak collections | Why |
|---|---|
| Downloading the resource pack from a Discord link; anything named EXM; the EXM power plan file and NVIDIA Profile Inspector profile | avgstef never downloads and runs third-party binaries. |
| Binary AMD values (Main3D, FlipQueueSize, ShaderCache, TFQ, HDCP ProtectionControl) | They are tied to one specific display path (`DisplayPath_4\EDID_…`) and binary encoding; written to another PC they do nothing or break HDCP playback. |
| `bcdedit /set numproc` | Already Windows' default (all processors). |
| `fsutil disabledeletenotify 0` / `encryptpagingfile 0` | Already Windows' defaults (TRIM on, paging file not encrypted). |
| `netsh int tcp set global chimney=enabled` | TCP Chimney was removed from Windows 10 1709 and later; the command fails. |
| Deleting the whole Microsoft Edge folder with `rd /s /q` | Replaced by Microsoft's official uninstaller, which keeps WebView2 so other apps still work. |
| Turning off Windows Defender or the Windows Firewall | Never done by avgstef. |
