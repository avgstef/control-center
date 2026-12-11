using avgstef.Core.Optimization;

namespace avgstef.Modules.Optimization;

/// <summary>
/// Expert tweaks imported from the tweak scripts. Every one carries a caution shown beside it, is never selected by a
/// preset, asks for confirmation, saves the original values and can be undone. Driver keys are matched to the real
/// device (for example the graphics card's own key) instead of a guessed <c>\0000</c> slot.
/// </summary>
public static partial class TweakCatalog
{
    private const string Kernel = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    private const string MemoryManagement = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    private const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";
    private const string GpuClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\*";
    private const string NvidiaFilter = "ProviderName=NVIDIA";
    private const string AmdFilter = "ProviderName=Advanced Micro Devices|AMD|ATI Technologies";
    private const string Autologger = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger";
    private const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string NvidiaTaskSuffix = "_{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}";

    /// <summary>avgstef's copy of the Ultimate Performance plan, so it can be found again and removed on undo.</summary>
    internal const string UltimatePlanCopy = avgstef.Core.Gaming.PowerPlanIds.UltimateCopy;

    private const string Placebo = "No measurable effect has been documented for these values; Windows may ignore them. Included because your tweak script sets them.";

    private static RegistryChange Gpu(string filter, string name, int value)
        => new(RegistryHive.LocalMachine, GpuClass, name, RegistryValueType.DWord, value, "not set (driver default)", Filter: filter);

    private static RegistryChange Logger(string name, string windowsDefault = "1")
        => new(RegistryHive.LocalMachine, $@"{Autologger}\{name}", "Start", RegistryValueType.DWord, 0, windowsDefault, RequiresKey: true);

    private static RegistryChange Guarded(string key, string guard, string name, int value, string windowsDefault)
        => new(RegistryHive.LocalMachine, key, name, RegistryValueType.DWord, value, windowsDefault, GuardKey: guard);

    private static RegistryChange Existing(string key, string name, int value, string windowsDefault)
        => new(RegistryHive.LocalMachine, key, name, RegistryValueType.DWord, value, windowsDefault, RequiresKey: true);

    private static SystemAction TaskOff(string path) => new(SystemActionKind.ScheduledTask, path, "Disabled", "Enabled");

    private static SystemAction Power(string group, string setting, int ac, string windowsDefault, int? dc = null)
        => new(SystemActionKind.PowerSetting, $"{group} {setting}", ac.ToString(System.Globalization.CultureInfo.InvariantCulture), windowsDefault,
            dc?.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static SystemAction Boot(string element, string value, string windowsDefault) => new(SystemActionKind.BootSetting, element, value, windowsDefault);

    private static TweakDefinition Expert(
        string id, string name, string category, string description, string benefit, string drawbacks, string caution,
        RiskLevel risk, TweakEffect effect, IReadOnlyList<RegistryChange> changes, IReadOnlyList<SystemAction>? actions = null, int minimumBuild = 0)
        => new(id, name, category, description, benefit, drawbacks, risk, TweakLevel.Aggressive, effect, changes,
            MinimumBuild: minimumBuild, ManualOnly: true, Caution: caution, Actions: actions);

    private static IEnumerable<TweakDefinition> ExpertTweaks() =>
    [
        // ================================================================== CPU & scheduling
        Expert("cpu.games-task-latency", "Mark games as latency-sensitive (MMCSS)", "CPU & scheduling",
            "Adds the remaining MMCSS “Games” values from your scripts: latency sensitive, 1 ms clock rate, not background-only, all cores.",
            "Games that register with MMCSS are treated as latency-critical.",
            "Most games do not register with MMCSS, so the effect is usually small.",
            "Undocumented combination; harmless but often has no visible effect.",
            RiskLevel.Low, TweakEffect.Restart,
            [
                MachineText($@"{SystemProfile}\Tasks\Games", "Latency Sensitive", "True", "not set"),
                Machine($@"{SystemProfile}\Tasks\Games", "Clock Rate", 10000, "10000"),
                MachineText($@"{SystemProfile}\Tasks\Games", "Background Only", "False", "False"),
                Machine($@"{SystemProfile}\Tasks\Games", "Affinity", 0, "0"),
            ]),

        Expert("cpu.distribute-timers", "Spread timer interrupts across cores", "CPU & scheduling",
            "Lets the kernel run timer expirations on other cores instead of only core 0 (DistributeTimers).",
            "Can lower DPC latency on core 0 under heavy load.",
            "Slightly more cross-core wake-ups; results vary between CPUs.",
            "Kernel scheduling change. If you notice stutter or audio crackling, undo it.",
            RiskLevel.Medium, TweakEffect.Restart,
            [Machine(Kernel, "DistributeTimers", 1, "not set")]),

        Expert("cpu.driver-thread-priority", "Run USB, network and NVIDIA driver threads at top priority", "CPU & scheduling",
            "Sets ThreadPriority 31 (real-time) for the USB 3 controller and hub, NDIS networking and the NVIDIA driver, when installed.",
            "Input and network packets are handled ahead of almost everything else.",
            "Real-time driver threads can starve other work, causing stutter or freezes under load.",
            "Real-time priority for drivers can make Windows freeze if a driver misbehaves. Undo it at the first sign of hangs.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Guarded($@"{Services}\usbxhci\Parameters", $@"{Services}\usbxhci", "ThreadPriority", 31, "not set"),
                Guarded($@"{Services}\USBHUB3\Parameters", $@"{Services}\USBHUB3", "ThreadPriority", 31, "not set"),
                Guarded($@"{Services}\NDIS\Parameters", $@"{Services}\NDIS", "ThreadPriority", 31, "not set"),
                Guarded($@"{Services}\nvlddmkm\Parameters", $@"{Services}\nvlddmkm", "ThreadPriority", 31, "not set"),
            ]),

        Expert("cpu.csrss-priority", "Raise the priority of the Windows subsystem (csrss)", "CPU & scheduling",
            "Sets csrss.exe, which handles mouse and keyboard input for windows, to high CPU and I/O priority.",
            "Some users report snappier input under heavy CPU load.",
            "Raising a core system process can starve apps; the benefit is unproven.",
            "Changes the priority of a critical Windows process. If Windows feels unstable, undo it.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Machine($@"{Ifeo}\csrss.exe\PerfOptions", "CpuPriorityClass", 4, "not set"),
                Machine($@"{Ifeo}\csrss.exe\PerfOptions", "IoPriority", 3, "not set"),
            ]),

        Expert("cpu.irq-priority", "Raise clock and IRQ 16 priority", "CPU & scheduling",
            "Sets IRQ8Priority and IRQ16Priority, values from Windows 9x/NT-era tuning guides.",
            "None measurable on current Windows.",
            "None, other than clutter in the registry.",
            Placebo,
            RiskLevel.Low, TweakEffect.Restart,
            [
                Machine(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "IRQ8Priority", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "IRQ16Priority", 2, "not set"),
            ]),

        // ================================================================== Boot & timers
        Expert("boot.dynamic-tick", "Turn off dynamic tick", "Boot & timers",
            "Keeps the system timer ticking at a fixed rate instead of pausing it when idle (bcdedit disabledynamictick yes).",
            "Can make timer-sensitive games and audio slightly more consistent.",
            "The CPU wakes up more often, so laptops use more battery and run warmer.",
            "Changes the boot configuration. With BitLocker on, have your recovery key ready in case Windows asks for it.",
            RiskLevel.Medium, TweakEffect.Restart, [],
            [Boot("disabledynamictick", "yes", "not set (dynamic tick on)")]),

        Expert("boot.platform-timer", "Use the platform tick and not HPET", "Boot & timers",
            "Removes a forced HPET clock and makes Windows use the platform timer tick (bcdedit useplatformclock removed, useplatformtick yes).",
            "May lower timer latency on some systems.",
            "On some PCs the clock drifts or games run worse; results depend on the motherboard.",
            "Changes the boot configuration. With BitLocker on, have your recovery key ready in case Windows asks for it.",
            RiskLevel.Medium, TweakEffect.Restart, [],
            [
                Boot("useplatformclock", string.Empty, "not set"),
                Boot("useplatformtick", "yes", "not set"),
            ]),

        // ================================================================== Power plan
        Expert("power.ultimate-plan", "Switch to the Ultimate Performance power plan", "Power",
            "Creates a copy of Windows' hidden Ultimate Performance plan and makes it active. Undo switches back to your previous plan and removes the copy.",
            "Removes micro-latencies from power management: the CPU never parks or downclocks deeply.",
            "Much higher idle power use and heat; not useful on battery.",
            "Laptops lose a lot of battery life. Power-plan tweaks below change whichever plan is active when you apply them.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [new SystemAction(SystemActionKind.PowerPlan, avgstef.Core.Gaming.PowerPlanIds.UltimateTemplate, UltimatePlanCopy, "Balanced")]),

        Expert("power.min-processor-state", "Keep the CPU at full speed when plugged in", "Power",
            "Sets the active plan's minimum processor state to 100% while plugged in (PROCTHROTTLEMIN).",
            "The CPU never ramps down, removing clock ramp-up delay.",
            "More heat, fan noise and power use at idle.",
            "Your CPU runs at full clock all the time while plugged in.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [Power("SUB_PROCESSOR", "PROCTHROTTLEMIN", 100, "5%")]),

        Expert("power.core-parking", "Turn off CPU core parking", "Power",
            "Keeps every core unparked while plugged in (CPMINCORES 100) and unhides the setting in Power Options.",
            "Threads never wait for a parked core to wake.",
            "Higher idle power use.",
            "More power use and heat; little benefit on modern CPUs that park cores quickly.",
            RiskLevel.Medium, TweakEffect.Immediate,
            [Existing($@"{PowerKey}\PowerSettings\54533251-82be-4824-96c1-47b60b740d00\0cc5b647-c1df-4637-891a-dec35c318583", "ValueMin", 0, "0")],
            [Power("SUB_PROCESSOR", "CPMINCORES", 100, "plan default")]),

        Expert("power.processor-idle", "Turn off processor idle scaling and throttle states", "Power",
            "Sets the active plan's processor idle scaling and turns off processor throttle states while plugged in.",
            "Keeps the processor in its fastest states.",
            "Higher temperatures and power draw.",
            "Some CPUs ignore these settings; where they apply, power use and heat go up.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                Power("SUB_PROCESSOR", "IDLESCALING", 1, "plan default"),
                Power("SUB_PROCESSOR", "THROTTLING", 0, "plan default"),
            ]),

        Expert("power.active-cooling", "Prefer fans over slowing the CPU", "Power",
            "Sets the system cooling policy to active on mains and battery (SYSCOOLPOL 1).",
            "The PC spins up fans before it reduces CPU speed.",
            "Louder fans; more battery use on laptops.",
            "Fans run more often and louder.",
            RiskLevel.Low, TweakEffect.Immediate, [],
            [Power("SUB_PROCESSOR", "SYSCOOLPOL", 1, "plan default", dc: 1)]),

        Expert("power.no-sleep", "Turn off sleep, hybrid sleep and away mode", "Power",
            "Turns off standby states, hybrid sleep and away mode in the active plan while plugged in.",
            "The PC never drops into a sleep state that can interrupt long downloads or streams.",
            "The PC cannot sleep while plugged in, so it uses power all night unless you shut it down.",
            "Your PC will not sleep while plugged in.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                Power("SUB_SLEEP", "AWAYMODE", 0, "plan default"),
                Power("SUB_SLEEP", "ALLOWSTANDBY", 0, "1"),
                Power("SUB_SLEEP", "HYBRIDSLEEP", 0, "plan default"),
            ]),

        Expert("power.event-processor", "Turn off the power event processor", "Power",
            "Sets EventProcessorEnabled 0, which stops Windows' power event processor.",
            "Removes one source of background power-state transitions.",
            "Power plan changes, battery saver and some sleep behaviour may stop working.",
            "Can stop power plans and battery saver from working properly. Undo it if power settings misbehave.",
            RiskLevel.High, TweakEffect.Restart,
            [Machine(PowerKey, "EventProcessorEnabled", 0, "1")]),

        Expert("power.latency-tolerance", "Latency tolerance and timer coalescing values", "Power",
            "Writes the latency tolerance, D3 transition and CoalescingTimerInterval values from your scripts.",
            "Aims to keep devices and timers from waiting in low-power states.",
            "None known, other than clutter in the registry.",
            Placebo,
            RiskLevel.Low, TweakEffect.Restart,
            [
                Existing(@"SYSTEM\CurrentControlSet\Services\DXGKrnl", "MonitorLatencyTolerance", 1, "not set"),
                Existing(@"SYSTEM\CurrentControlSet\Services\DXGKrnl", "MonitorRefreshLatencyTolerance", 1, "not set"),
                Machine(PowerKey, "ExitLatency", 1, "not set"),
                Machine(PowerKey, "ExitLatencyCheckEnabled", 1, "not set"),
                Machine(PowerKey, "Latency", 1, "not set"),
                Machine(PowerKey, "LatencyToleranceDefault", 1, "not set"),
                Machine(PowerKey, "LatencyToleranceFSVP", 1, "not set"),
                Machine(PowerKey, "LatencyTolerancePerfOverride", 1, "not set"),
                Machine(PowerKey, "LatencyToleranceScreenOffIR", 1, "not set"),
                Machine(PowerKey, "LatencyToleranceVSyncEnabled", 1, "not set"),
                Machine(PowerKey, "RtlCapabilityCheckLatency", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyActivelyUsed", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyIdleLongTime", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyIdleMonitorOff", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyIdleNoContext", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyIdleShortTime", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultD3TransitionLatencyIdleVeryLongTime", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Power", "DefaultLatencyToleranceIdle0", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager", "CoalescingTimerInterval", 0, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "CoalescingTimerInterval", 0, "not set"),
                Machine(MemoryManagement, "CoalescingTimerInterval", 0, "not set"),
                Machine(Kernel, "CoalescingTimerInterval", 0, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Executive", "CoalescingTimerInterval", 0, "not set"),
                Machine($@"{PowerKey}\ModernSleep", "CoalescingTimerInterval", 0, "not set"),
                Machine(PowerKey, "CoalescingTimerInterval", 0, "not set"),
            ]),

        Expert("power.usb-device-power", "Turn off power saving on every USB device", "Power",
            "Turns off selective suspend, D3 cold and enhanced power management for each connected USB device.",
            "Mice, keyboards, headsets and controllers never drop into a low-power state.",
            "Higher idle power use; on laptops, noticeably less battery life.",
            "Applies to every USB device currently known to Windows; new devices keep their defaults.",
            RiskLevel.Medium, TweakEffect.Restart,
            [
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "AllowIdleIrpInD3", 0, "driver default"),
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "D3ColdSupported", 0, "driver default"),
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "DeviceSelectiveSuspended", 0, "driver default"),
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "EnableSelectiveSuspend", 0, "driver default"),
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "EnhancedPowerManagementEnabled", 0, "driver default"),
                Existing(@"SYSTEM\CurrentControlSet\Enum\USB\*\*\Device Parameters", "SelectiveSuspendEnabled", 0, "driver default"),
            ]),

        // ================================================================== GPU & graphics
        Expert("gpu.msi-mode", "Use message-signalled interrupts for the graphics card", "GPU & graphics",
            "Turns on MSI mode for display adapters that support it (only where Windows already lists MSI support).",
            "Can lower interrupt latency for the GPU.",
            "Most modern drivers already use MSI; rarely it causes a black screen until undone.",
            "If the screen stays black after a restart, start Windows in Safe Mode and undo it in avgstef.",
            RiskLevel.High, TweakEffect.Restart,
            [new(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\PCI\*\*\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties",
                "MSISupported", RegistryValueType.DWord, 1, "driver default", RequiresKey: true, Filter: "Class=Display")]),

        Expert("gpu.nvidia-latency", "NVIDIA driver latency values", "GPU & graphics",
            "Writes the low-latency and power-gating values from your scripts into your NVIDIA card's own driver key.",
            "Aims to shorten the driver's idle and flip timings.",
            "Higher idle power. A driver update resets these values.",
            "Undocumented NVIDIA driver values. If you see flicker or crashes, undo it.",
            RiskLevel.Medium, TweakEffect.Restart,
            [
                Gpu(NvidiaFilter, "D3PCLatency", 1), Gpu(NvidiaFilter, "F1TransitionLatency", 1), Gpu(NvidiaFilter, "LOWLATENCY", 1),
                Gpu(NvidiaFilter, "Node3DLowLatency", 1), Gpu(NvidiaFilter, "PciLatencyTimerControl", 20), Gpu(NvidiaFilter, "RMDeepL1EntryLatencyUsec", 1),
                Gpu(NvidiaFilter, "RmGspcMaxFtuS", 1), Gpu(NvidiaFilter, "RmGspcMinFtuS", 1), Gpu(NvidiaFilter, "RmGspcPerioduS", 1),
                Gpu(NvidiaFilter, "RMLpwrEiIdleThresholdUs", 1), Gpu(NvidiaFilter, "RMLpwrGrIdleThresholdUs", 1), Gpu(NvidiaFilter, "RMLpwrGrRgIdleThresholdUs", 1),
                Gpu(NvidiaFilter, "RMLpwrMsIdleThresholdUs", 1), Gpu(NvidiaFilter, "VRDirectFlipDPCDelayUs", 1), Gpu(NvidiaFilter, "VRDirectFlipTimingMarginUs", 1),
                Gpu(NvidiaFilter, "VRDirectJITFlipMsHybridFlipDelayUs", 1), Gpu(NvidiaFilter, "vrrCursorMarginUs", 1), Gpu(NvidiaFilter, "vrrDeflickerMarginUs", 1),
                Gpu(NvidiaFilter, "vrrDeflickerMaxUs", 1),
            ]),

        Expert("gpu.nvidia-preemption", "Turn off NVIDIA GPU preemption", "GPU & graphics",
            "Turns off graphics and compute preemption and write combining in the NVIDIA driver (nvlddmkm).",
            "Some players report lower input latency in a few games.",
            "A long GPU task can freeze the screen; turning off write combining can lower performance.",
            "Can cause screen freezes or driver resets (TDR). Undo it if games crash.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Existing($@"{Services}\nvlddmkm", "DisablePreemption", 1, "not set"),
                Existing($@"{Services}\nvlddmkm", "DisableCudaContextPreemption", 1, "not set"),
                Existing($@"{Services}\nvlddmkm", "EnableCEPreemption", 0, "not set"),
                Existing($@"{Services}\nvlddmkm", "DisablePreemptionOnS3S4", 1, "not set"),
                Existing($@"{Services}\nvlddmkm", "ComputePreemption", 0, "not set"),
                Existing($@"{Services}\nvlddmkm", "DisableWriteCombining", 1, "not set"),
            ]),

        Expert("gpu.nvidia-telemetry", "Turn off NVIDIA telemetry and update checks", "GPU & graphics",
            "Turns off NVIDIA's telemetry flags and its crash-report, telemetry monitor, update-check and GeForce Experience self-update tasks.",
            "Less background activity from the NVIDIA driver.",
            "No automatic NVIDIA driver update notices; check for drivers on the Drivers page instead.",
            "You will not be told about new NVIDIA drivers automatically.",
            RiskLevel.Low, TweakEffect.Immediate,
            [
                Guarded(@"SOFTWARE\NVIDIA Corporation\Global\FTS", @"SOFTWARE\NVIDIA Corporation", "EnableRID66610", 0, "1"),
                Guarded(@"SOFTWARE\NVIDIA Corporation\Global\FTS", @"SOFTWARE\NVIDIA Corporation", "EnableRID64640", 0, "1"),
                Guarded(@"SOFTWARE\NVIDIA Corporation\Global\FTS", @"SOFTWARE\NVIDIA Corporation", "EnableRID44231", 0, "1"),
            ],
            [
                TaskOff($@"\NvTmRep_CrashReport1{NvidiaTaskSuffix}"), TaskOff($@"\NvTmRep_CrashReport2{NvidiaTaskSuffix}"),
                TaskOff($@"\NvTmRep_CrashReport3{NvidiaTaskSuffix}"), TaskOff($@"\NvTmRep_CrashReport4{NvidiaTaskSuffix}"),
                TaskOff($@"\NvDriverUpdateCheckDaily{NvidiaTaskSuffix}"), TaskOff($@"\NVIDIA GeForce Experience SelfUpdate{NvidiaTaskSuffix}"),
                TaskOff($@"\NvTmMon{NvidiaTaskSuffix}"),
            ]),

        Expert("gpu.amd-power-gating", "Turn off AMD power gating and ULPS", "GPU & graphics",
            "Writes the power-gating, clock-gating, ASPM, ULPS and driver values from your scripts into your AMD card's own driver key.",
            "The GPU never drops into deep idle states, which can remove clock ramp-up stutter.",
            "Higher idle power and temperature. A driver update resets these values.",
            "Raises idle power and heat. Turning off ULPS can cause black screens with several monitors; undo it if that happens.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Gpu(AmdFilter, "DisableSAMUPowerGating", 1), Gpu(AmdFilter, "DisableUVDPowerGatingDynamic", 1), Gpu(AmdFilter, "DisableVCEPowerGating", 1),
                Gpu(AmdFilter, "DisablePowerGating", 1), Gpu(AmdFilter, "DisableDrmdmaPowerGating", 1), Gpu(AmdFilter, "EnableVceSwClockGating", 1),
                Gpu(AmdFilter, "EnableUvdClockGating", 1), Gpu(AmdFilter, "EnableAspmL0s", 0), Gpu(AmdFilter, "EnableAspmL1", 0),
                Gpu(AmdFilter, "EnableUlps", 0), Gpu(AmdFilter, "PP_SclkDeepSleepDisable", 1), Gpu(AmdFilter, "KMD_DeLagEnabled", 1),
                Gpu(AmdFilter, "KMD_FRTEnabled", 0), Gpu(AmdFilter, "DisableDMACopy", 1), Gpu(AmdFilter, "DisableBlockWrite", 0),
                Gpu(AmdFilter, "StutterMode", 0), Gpu(AmdFilter, "KMD_EnableComputePreemption", 0),
                new(RegistryHive.LocalMachine, GpuClass, "EnableUlps_NA", RegistryValueType.String, "0", "not set", Filter: AmdFilter),
                Service("amdlog", 4, "3"),
            ]),

        Expert("gpu.amd-thermal-throttling", "Turn off AMD automatic thermal throttling", "GPU & graphics",
            "Sets PP_ThermalAutoThrottlingEnable 0 in your AMD card's driver key.",
            "The card does not lower its clocks when it gets hot.",
            "The card can run much hotter; it relies on its emergency shutdown alone.",
            "DANGER: can overheat and shorten the life of your graphics card. Only for cards with strong cooling, and watch temperatures on the Hardware page.",
            RiskLevel.High, TweakEffect.Restart,
            [Gpu(AmdFilter, "PP_ThermalAutoThrottlingEnable", 0)]),

        Expert("gpu.iommu-contiguous", "Map GPU memory contiguously through the IOMMU", "GPU & graphics",
            "Sets DpiMapIommuContiguous 1 for the graphics kernel.",
            "Aims to reduce IOMMU overhead for GPU memory.",
            "Undocumented; effect not shown.",
            Placebo,
            RiskLevel.Low, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "DpiMapIommuContiguous", 1, "not set")]),

        // ================================================================== Memory & storage
        Expert("memory.compression-off", "Turn off memory compression", "Memory & storage",
            "Stops Windows compressing memory pages in RAM (Disable-MMAgent -MemoryCompression).",
            "Saves a little CPU time on PCs with lots of RAM.",
            "With less RAM, Windows pages to disk sooner, which is much slower.",
            "Only worth it with 32 GB of RAM or more. Needs the SysMain service running to change.",
            RiskLevel.Medium, TweakEffect.Restart, [],
            [new SystemAction(SystemActionKind.MemoryAgent, "MemoryCompression", "False", "True")]),

        Expert("memory.page-combining-off", "Turn off memory page combining", "Memory & storage",
            "Stops Windows merging identical memory pages (Disable-MMAgent -PageCombining).",
            "Saves a little background CPU time.",
            "Uses slightly more RAM.",
            "Small effect either way. Needs the SysMain service running to change.",
            RiskLevel.Low, TweakEffect.Restart, [],
            [new SystemAction(SystemActionKind.MemoryAgent, "PageCombining", "False", "True")]),

        Expert("memory.large-system-cache", "Use a large file system cache", "Memory & storage",
            "Makes Windows favour the file cache over app memory (LargeSystemCache 1), a server-style setting.",
            "Faster repeated file access on PCs with plenty of RAM.",
            "Apps and games can be paged out sooner, causing stutter.",
            "Server setting; on a gaming PC it often makes things worse.",
            RiskLevel.Medium, TweakEffect.Restart,
            [Machine(MemoryManagement, "LargeSystemCache", 1, "0")]),

        Expert("memory.paging-executive", "Keep Windows' kernel in RAM", "Memory & storage",
            "Stops Windows paging kernel-mode code and drivers to disk (DisablePagingExecutive 1).",
            "Kernel code is never read back from disk.",
            "Uses some more RAM that apps cannot have.",
            "Little benefit with an SSD; uses RAM.",
            RiskLevel.Low, TweakEffect.Restart,
            [Machine(MemoryManagement, "DisablePagingExecutive", 1, "0")]),

        Expert("memory.prefetch-off", "Turn off Prefetch and Superfetch", "Memory & storage",
            "Stops Windows preloading apps it expects you to open (EnablePrefetcher 0, EnableSuperfetch 0).",
            "Fewer background disk reads.",
            "Apps and boot can be slower, especially on hard drives.",
            "Usually makes app launches slower. Not recommended on hard drives.",
            RiskLevel.Medium, TweakEffect.Restart,
            [
                Machine($@"{MemoryManagement}\PrefetchParameters", "EnablePrefetcher", 0, "3"),
                Machine($@"{MemoryManagement}\PrefetchParameters", "EnableSuperfetch", 0, "not set"),
            ]),

        Expert("memory.group-services", "Group Windows services into fewer processes", "Memory & storage",
            "Raises SvcHostSplitThresholdInKB so Windows hosts services together instead of one process each.",
            "Fewer svchost.exe processes and slightly less memory overhead.",
            "One crashing service can take others in the same process down with it.",
            "If a grouped service crashes, related services stop too.",
            RiskLevel.Medium, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", unchecked((int)0xFFFFFFFF), "3670016")]),

        Expert("storage.ntfs-memory", "Give NTFS more memory and a larger MFT zone", "Memory & storage",
            "Sets fsutil memoryusage 2 and mftzone 4 (NtfsMemoryUsage, NtfsMftZoneReservation).",
            "NTFS keeps more file metadata cached; the file table fragments less on full disks.",
            "Uses more RAM and reserves more disk space for the file table.",
            "Uses more RAM and disk space; benefit is mostly on busy file servers.",
            RiskLevel.Low, TweakEffect.Restart,
            [
                Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsMemoryUsage", 2, "not set (1)"),
                Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsMftZoneReservation", 4, "not set (1)"),
            ]),

        // ================================================================== Network
        Expert("net.nagle-off", "Turn off Nagle's algorithm on every network adapter", "Network",
            "Sets TcpAckFrequency 1, TCPNoDelay 1 and TcpDelAckTicks 0 on each network interface (the per-adapter keys Windows reads).",
            "Small TCP packets are sent and acknowledged immediately; can help TCP-based games and remote desktops.",
            "More packets on the network; most modern games use UDP and are unaffected.",
            "Slightly more network traffic; little effect on UDP games.",
            RiskLevel.Low, TweakEffect.Restart,
            [
                new(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\*", "TcpAckFrequency", RegistryValueType.DWord, 1, "not set (2)"),
                new(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\*", "TCPNoDelay", RegistryValueType.DWord, 1, "not set"),
                new(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\*", "TcpDelAckTicks", RegistryValueType.DWord, 0, "not set (2)"),
            ]),

        Expert("net.bufferbloat", "Bufferbloat fix: Compound TCP and normal auto-tuning", "Network",
            "Uses the CTCP congestion provider for Internet connections and makes sure TCP receive auto-tuning is Normal.",
            "Can lower latency spikes while something else downloads.",
            "On fast or long-distance links CUBIC (the default) can be faster.",
            "Changes how Windows manages TCP downloads. Undo it if downloads get slower.",
            RiskLevel.Low, TweakEffect.Immediate, [],
            [
                new SystemAction(SystemActionKind.TcpSetting, "CongestionProvider", "CTCP", "CUBIC"),
                new SystemAction(SystemActionKind.TcpSetting, "AutoTuningLevelLocal", "Normal", "Normal"),
            ]),

        Expert("net.dns-cache", "Tune the DNS cache", "Network",
            "Sets the DNS cache table sizes and keeps successful lookups for up to a day and SOA records for 5 minutes.",
            "Fewer repeated DNS lookups.",
            "A site that changes address may stay unreachable until the entry expires (use “Flush the DNS cache”).",
            "Mostly close to Windows' defaults; small effect.",
            RiskLevel.Low, TweakEffect.Restart,
            [
                Machine($@"{Services}\Dnscache\Parameters", "CacheHashTableBucketSize", 1, "not set"),
                Machine($@"{Services}\Dnscache\Parameters", "CacheHashTableSize", 384, "not set"),
                Machine($@"{Services}\Dnscache\Parameters", "MaxCacheEntryTtlLimit", 86400, "86400"),
                Machine($@"{Services}\Dnscache\Parameters", "MaxSOACacheEntryTtlLimit", 300, "300"),
            ]),

        // ================================================================== Input
        Expert("input.queue-size", "Smaller mouse and keyboard input buffers", "Input",
            "Sets the mouse and keyboard data queue sizes to 32 (Windows uses 100).",
            "Some players report slightly more direct input.",
            "Too small a queue can drop key presses or mouse movements under load.",
            "If keys or mouse movements get lost, undo it.",
            RiskLevel.Medium, TweakEffect.Restart,
            [
                Guarded($@"{Services}\mouclass\Parameters", $@"{Services}\mouclass", "MouseDataQueueSize", 32, "100"),
                Guarded($@"{Services}\kbdclass\Parameters", $@"{Services}\kbdclass", "KeyboardDataQueueSize", 32, "100"),
            ]),

        // ================================================================== Gaming
        Expert("gaming.fps-flags", "Games FPS registry flags", "Gaming",
            "Writes FpsAll, FpsStatusGames and FpsStatusGamesAll under HKCU\\Software\\Microsoft\\Games.",
            "None known.",
            "None known.",
            Placebo,
            RiskLevel.Low, TweakEffect.Immediate,
            [
                User(@"SOFTWARE\Microsoft\Games", "FpsAll", 1, 0),
                User(@"SOFTWARE\Microsoft\Games", "FpsStatusGames", 10, 0),
                User(@"SOFTWARE\Microsoft\Games", "FpsStatusGamesAll", 4, 0),
            ]),

        // ================================================================== Scheduled tasks
        new("tasks.telemetry", "Turn off telemetry scheduled tasks", "Scheduled tasks",
            "Disables the Customer Experience Improvement Program, compatibility appraiser, SQM and network trace tasks.",
            "Fewer background data-collection runs.",
            "Microsoft gets less compatibility data before feature updates.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate, [],
            Presets: Bal | Game | Max,
            Actions:
            [
                TaskOff(@"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator"),
                TaskOff(@"\Microsoft\Windows\Customer Experience Improvement Program\BthSQM"),
                TaskOff(@"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask"),
                TaskOff(@"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip"),
                TaskOff(@"\Microsoft\Windows\Customer Experience Improvement Program\Uploader"),
                TaskOff(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser"),
                TaskOff(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater"),
                TaskOff(@"\Microsoft\Windows\Application Experience\StartupAppTask"),
                TaskOff(@"\Microsoft\Windows\Application Experience\AitAgent"),
                TaskOff(@"\Microsoft\Windows\Autochk\Proxy"),
                TaskOff(@"\Microsoft\Windows\DiskFootprint\Diagnostics"),
                TaskOff(@"\Microsoft\Windows\PI\Sqm-Tasks"),
                TaskOff(@"\Microsoft\Windows\NetTrace\GatherNetworkInfo"),
                TaskOff(@"\Microsoft\Windows\Windows Error Reporting\QueueReporting"),
            ]),

        new("tasks.office-telemetry", "Turn off Office telemetry tasks", "Scheduled tasks",
            "Disables Microsoft Office's telemetry agent and subscription heartbeat tasks.",
            "Less background activity from Office.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate, [],
            Presets: Bal | Game | Max,
            Actions:
            [
                TaskOff(@"\Microsoft\Office\OfficeTelemetryAgentFallBack2016"),
                TaskOff(@"\Microsoft\Office\OfficeTelemetryAgentLogOn2016"),
                TaskOff(@"\Microsoft\Office\OfficeTelemetryAgentLogOn"),
                TaskOff(@"\Microsoft\Office\OfficeTelemetryAgentFallBack"),
                TaskOff(@"\Microsoft\Office\Office 15 Subscription Heartbeat"),
            ]),

        Expert("tasks.diagnostics", "Turn off disk and power diagnostic tasks", "Scheduled tasks",
            "Disables the disk diagnostic collector and resolver, power efficiency analysis and WinSAT tasks.",
            "Fewer background diagnostic runs.",
            "Windows stops warning you about a failing disk.",
            "You will not get Windows' early warning when a disk starts failing. Check disk health on the Hardware page.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                TaskOff(@"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector"),
                TaskOff(@"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticResolver"),
                TaskOff(@"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem"),
                TaskOff(@"\Microsoft\Windows\Maintenance\WinSAT"),
            ]),

        Expert("tasks.family-safety", "Turn off Family Safety tasks", "Scheduled tasks",
            "Disables the Microsoft Family Safety monitor, refresh and upload tasks.",
            "Fewer background tasks on PCs without parental controls.",
            "Microsoft Family parental controls stop working on this PC.",
            "Parental controls set up with Microsoft Family will stop working.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                TaskOff(@"\Microsoft\Windows\Shell\FamilySafetyMonitor"),
                TaskOff(@"\Microsoft\Windows\Shell\FamilySafetyRefresh"),
                TaskOff(@"\Microsoft\Windows\Shell\FamilySafetyUpload"),
            ]),

        Expert("tasks.time-sync", "Turn off automatic clock synchronisation tasks", "Scheduled tasks",
            "Disables the scheduled tasks that sync the clock with Microsoft's time servers.",
            "One less background network task.",
            "The clock slowly drifts; a clock that is off by minutes breaks secure websites and sign-ins.",
            "If websites show certificate errors or sign-ins fail, your clock has drifted; undo this.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                TaskOff(@"\Microsoft\Windows\Time Synchronization\ForceSynchronizeTime"),
                TaskOff(@"\Microsoft\Windows\Time Synchronization\SynchronizeTime"),
            ]),

        Expert("tasks.cloud-setup", "Turn off cloud setup and device information tasks", "Scheduled tasks",
            "Disables the CloudExperienceHost object task and the device information census task.",
            "Fewer background tasks.",
            "Some account and setup features may need them.",
            "May affect Microsoft account and device setup features.",
            RiskLevel.Medium, TweakEffect.Immediate, [],
            [
                TaskOff(@"\Microsoft\Windows\CloudExperienceHost\CreateObjectTask"),
                TaskOff(@"\Microsoft\Windows\Device Information\Device"),
            ]),

        // ================================================================== Privacy
        Expert("privacy.autologgers", "Turn off diagnostic event loggers", "Privacy",
            "Stops the always-on diagnostic event trace sessions from your scripts (setup, Wi-Fi, SMB, TCP/IP, SQM and more).",
            "Less background logging to disk.",
            "Troubleshooters and support have less information; boot optimisation (ReadyBoot) and event-based task triggers (UBPM) stop.",
            "Some of these loggers feed Windows troubleshooters, boot optimisation and task triggers.",
            RiskLevel.Medium, TweakEffect.Restart,
            [
                Logger("AppModel"), Logger("Cellcore"), Logger("Circular Kernel Context Logger"), Logger("CloudExperienceHostOobe"),
                Logger("DataMarket"), Logger("DiagLog"), Logger("HolographicDevice"), Logger("iclsClient"), Logger("iclsProxy"),
                Logger("LwtNetLog"), Logger("Mellanox-Kernel"), Logger("Microsoft-Windows-AssignedAccess-Trace"), Logger("Microsoft-Windows-Setup"),
                Logger("NBSMBLOGGER"), Logger("PEAuthLog"), Logger("RdrLog"), Logger("ReadyBoot"), Logger("SetupPlatform"),
                Logger("SetupPlatformTel"), Logger("SocketHeciServer"), Logger("SpoolerLogger"), Logger("SQMLogger"), Logger("TCPIPLOGGER"),
                Logger("TileStore"), Logger("UBPM"), Logger("WdiContextLog"), Logger("WFP-IPsec Trace"), Logger("WiFiDriverIHVSession"),
                Logger("WiFiDriverIHVSessionRepro"), Logger("WiFiSession"), Logger("WinPhoneCritical"),
            ]),

        // ================================================================== Security (expert)
        Expert("security.vbs", "Turn off virtualization-based security (VBS / HVCI)", "Security",
            "Turns off virtualization-based security and memory integrity by policy, and the matching boot settings.",
            "Can raise game performance by a few percent on some CPUs.",
            "Removes Windows' strongest protection against kernel malware and credential theft.",
            "SECURITY: removes core isolation and memory integrity. Some anti-cheat systems (e.g. Valorant, FACEIT) and company PCs require them.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity", 0, "not set"),
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "HVCIMATRequired", 0, "not set"),
            ],
            [
                Boot("isolatedcontext", "No", "not set"),
                Boot("allowedinmemorysettings", "0x0", "not set"),
            ]),

        Expert("security.cpu-mitigations", "Turn off Spectre and Meltdown mitigations", "Security",
            "Sets FeatureSettings, FeatureSettingsOverride and FeatureSettingsOverrideMask so Windows skips CPU side-channel mitigations.",
            "Can speed up older Intel CPUs in I/O-heavy work.",
            "Websites and other programs could read memory they should not.",
            "SECURITY: re-opens Spectre/Meltdown-class attacks that malicious programs can use to steal data.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Machine(MemoryManagement, "FeatureSettings", 1, "not set"),
                Machine(MemoryManagement, "FeatureSettingsOverride", 3, "not set"),
                Machine(MemoryManagement, "FeatureSettingsOverrideMask", 3, "not set"),
            ]),

        Expert("security.exploit-protection", "Turn off kernel exploit protections (CFG, SEHOP, ASLR)", "Security",
            "Turns off Control Flow Guard, structured exception chain validation (SEHOP) and forced image relocation (ASLR).",
            "Removes small run-time checks.",
            "Bugs in apps become much easier for attackers to exploit.",
            "SECURITY: makes exploits against your apps and browser far easier. Some games' anti-cheat refuse to run without CFG.",
            RiskLevel.High, TweakEffect.Restart,
            [
                Machine(MemoryManagement, "EnableCfg", 0, "not set"),
                Machine(Kernel, "DisableExceptionChainValidation", 1, "not set"),
                Machine(Kernel, "KernelSEHOPEnabled", 0, "not set"),
                Machine(MemoryManagement, "MoveImages", 0, "not set"),
            ]),

        Expert("security.protection-mode", "Relax kernel object protection", "Security",
            "Sets Session Manager ProtectionMode 0, weakening the security of shared system objects.",
            "None measurable.",
            "Programs running as you can tamper with objects shared by other users and services.",
            "SECURITY: weakens isolation between programs. " + Placebo,
            RiskLevel.High, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager", "ProtectionMode", 0, "1")]),

        Expert("security.tsx", "Allow Intel TSX", "Security",
            "Sets DisableTsx 0 so Intel Transactional Synchronization Extensions stay on.",
            "A few workloads that use TSX run faster.",
            "TSX is the basis of the TAA side-channel vulnerability.",
            "SECURITY: re-opens the TSX Asynchronous Abort (TAA) data leak on affected Intel CPUs.",
            RiskLevel.High, TweakEffect.Restart,
            [Machine(Kernel, "DisableTsx", 0, "not set (1 on affected CPUs)")]),

        Expert("security.smartscreen", "Turn off SmartScreen", "Security",
            "Turns off SmartScreen checks for downloaded apps and files by policy, and its scheduled task.",
            "No “Windows protected your PC” prompt for unknown apps.",
            "Known malicious downloads are no longer blocked.",
            "SECURITY: Windows stops warning you about known malicious downloads and phishing apps.",
            RiskLevel.High, TweakEffect.SignOut,
            [
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0, "not set"),
                MachineText(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled", "Off", "Warn"),
            ],
            [TaskOff(@"\Microsoft\Windows\AppID\SmartScreenSpecific")]),

        Expert("security.defender-loggers", "Turn off Defender and TPM event loggers", "Security",
            "Stops the Defender API and audit loggers and the TPM loggers.",
            "Slightly less background logging.",
            "Security tools and incident investigation lose their records.",
            "SECURITY: Defender's audit trail stops. Tamper Protection may block this; turning Tamper Protection off is up to you.",
            RiskLevel.High, TweakEffect.Restart,
            [Logger("DefenderApiLogger"), Logger("DefenderAuditLogger"), Logger("Tpm"), Logger("TPMProvisioningService")]),

        // ================================================================== Windows Update (expert)
        Expert("update.automatic-off", "Turn off automatic Windows updates", "Windows Update",
            "Sets the NoAutoUpdate policy, so Windows only installs updates when you check yourself (for example in avgstef's Update center).",
            "No surprise downloads or restarts.",
            "Security fixes arrive only when you remember to check.",
            "SECURITY: you must install updates yourself. Check the Update center at least once a month.",
            RiskLevel.High, TweakEffect.Restart,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", 1, "not set")]),

        Expert("update.services-off", "Block Windows Update completely", "Windows Update",
            "Disables the Windows Update and Update Orchestrator services and the Store's automatic app update task (what Windows Update Blocker does).",
            "Windows cannot download or install anything on its own.",
            "No security updates, Defender definition updates through Windows Update, Store downloads or avgstef Update center.",
            "SECURITY: blocks all updates, including security fixes; the Microsoft Store and avgstef's Update center stop working. Windows may turn the services back on itself.",
            RiskLevel.High, TweakEffect.Restart,
            [Service("wuauserv", 4, "3"), Service("UsoSvc", 4, "2")],
            [TaskOff(@"\Microsoft\Windows\WindowsUpdate\Automatic App Update")]),

        Expert("update.maintenance-off", "Turn off automatic maintenance", "Windows Update",
            "Stops Windows' nightly automatic maintenance (MaintenanceDisabled 1).",
            "No background maintenance burst while the PC is idle.",
            "Drive optimisation (TRIM), update installs, security scans and cleanup no longer run on their own.",
            "SSD TRIM, disk cleanup and scheduled scans stop running automatically.",
            RiskLevel.High, TweakEffect.Immediate,
            [Machine(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 1, "not set")]),
    ];
}
