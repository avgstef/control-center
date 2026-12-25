using avgstef.Core.Optimization;

namespace avgstef.Modules.Optimization;

/// <summary>
/// avgstef's tweaks. Each one is a documented registry setting that Windows itself reads, with its Windows default,
/// so it can be reviewed, verified and undone. Expert tweaks (TweakCatalog.Expert.cs) carry a caution, are never in a
/// preset and ask for confirmation. Windows Defender and the Firewall are never turned off. See documentation/optimization-catalog.md.
/// </summary>
public static partial class TweakCatalog
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string ContentDelivery = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string SystemProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Services = @"SYSTEM\CurrentControlSet\Services";

    // Preset shorthands.
    private const TweakPreset Saver = TweakPreset.PowerSaver;
    private const TweakPreset Bal = TweakPreset.Balanced;
    private const TweakPreset Game = TweakPreset.Gaming;
    private const TweakPreset Max = TweakPreset.ExtremePerformance;
    private const TweakPreset Everywhere = Saver | Bal | Game | Max;

    private static RegistryChange User(string key, string name, int value, int windowsDefault)
        => new(RegistryHive.CurrentUser, key, name, RegistryValueType.DWord, value, windowsDefault.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static RegistryChange UserText(string key, string name, string value, string windowsDefault)
        => new(RegistryHive.CurrentUser, key, name, RegistryValueType.String, value, windowsDefault);

    private static RegistryChange Machine(string key, string name, int value, string windowsDefault)
        => new(RegistryHive.LocalMachine, key, name, RegistryValueType.DWord, value, windowsDefault);

    private static RegistryChange MachineText(string key, string name, string value, string windowsDefault)
        => new(RegistryHive.LocalMachine, key, name, RegistryValueType.String, value, windowsDefault);

    /// <summary>Sets a service's start type (4 = disabled). Skipped when the service is not installed; never creates one.</summary>
    private static RegistryChange Service(string name, int start, string windowsDefault)
        => new(RegistryHive.LocalMachine, $@"{Services}\{name}", "Start", RegistryValueType.DWord, start, windowsDefault, RequiresKey: true);

    /// <summary>
    /// Switches that take real protection away from the PC. avgstef no longer offers them; they stay in the catalog so
    /// everybody who used one can still undo it.
    /// </summary>
    private static readonly Dictionary<string, string> Retired = new(StringComparer.Ordinal)
    {
        ["security.vbs"] = "It removes Windows' strongest protection against malware in the kernel, and anti-cheats such as FACEIT need it on more and more PCs.",
        ["security.cpu-mitigations"] = "It lets malicious programs and websites read data they should never see.",
        ["security.exploit-protection"] = "It makes mistakes in your apps and browser much easier to attack.",
        ["security.protection-mode"] = "It lets programs tamper with each other, and nothing gets faster.",
        ["security.smartscreen"] = "It stops the warning about known malicious downloads.",
        ["security.tsx"] = "It opens a data leak in Intel processors again, and hardly any program gets faster.",
        ["security.defender-loggers"] = "Windows protects these records and refuses the change. Without them nobody can find out how malware got in.",
        ["update.services-off"] = "Without updates the PC gets no security fixes.",
        ["gpu.amd-thermal-throttling"] = "The graphics card can overheat and wear out.",
    };

    public static IReadOnlyList<TweakDefinition> All { get; } = [.. StandardTweaks()
        .Concat(MoreTweaks())
        .Concat(ExpertTweaks())
        .Select(t => Retired.TryGetValue(t.Id, out var reason) ? t with { RetiredBecause = reason } : t)];

    /// <summary>The tweaks avgstef offers, without the retired ones.</summary>
    public static IEnumerable<TweakDefinition> Offered => All.Where(t => !t.IsRetired);

    private static IEnumerable<TweakDefinition> StandardTweaks() =>
    [
        // ================================================================== CPU & scheduling
        new("cpu.foreground-priority", "Prioritise the app you are using", "CPU & scheduling",
            "Gives the foreground app shorter, variable time slices with a bigger priority boost (Win32PrioritySeparation 0x26).",
            "Games and the window you are working in react a little faster when background tasks are busy.",
            "Long background jobs such as renders or compiles can take slightly longer.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [Machine(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26, "2")],
            Presets: Game | Max),

        new("cpu.multimedia-responsiveness", "Reserve less CPU for background multimedia", "CPU & scheduling",
            "Lowers the share of the processor that Windows keeps for background work from 20% to 10%, the lowest value it accepts (SystemResponsiveness).",
            "Games and audio apps that register with Windows' multimedia scheduler (MMCSS) get a little more of the processor.",
            "Background tasks get less CPU while such an app runs. Nothing changes for games that do not register.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Machine(SystemProfile, "SystemResponsiveness", 10, "20")],
            Presets: Game | Max),

        new("cpu.games-task-priority", "Raise the priority of games", "CPU & scheduling",
            "Puts the “Games” task of Windows' multimedia scheduler (MMCSS) in the high scheduling category.",
            "Threads that a game registers as “Games” run ahead of ordinary work.",
            "Many games do not register, and then nothing changes.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [MachineText($@"{SystemProfile}\Tasks\Games", "Scheduling Category", "High", "Medium")],
            Presets: Game | Max)
        {
            // Written until version 2.1. Microsoft documents them as not used, or as fixed once the category is high.
            Formerly =
            [
                Machine($@"{SystemProfile}\Tasks\Games", "GPU Priority", 8, "8"),
                Machine($@"{SystemProfile}\Tasks\Games", "Priority", 6, "2"),
                MachineText($@"{SystemProfile}\Tasks\Games", "SFIO Priority", "High", "Normal"),
            ],
        },

        // ================================================================== GPU & graphics
        new("gpu.hardware-scheduling", "Turn on hardware-accelerated GPU scheduling", "GPU & graphics",
            "Lets a supported graphics card manage its own video memory scheduling (HwSchMode).",
            "Can lower latency and CPU overhead in games; required for DLSS Frame Generation.",
            "Needs a recent GPU and driver; on unsupported hardware Windows ignores it. Rarely causes stutter in older games.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, "1")],
            MinimumBuild: 19041, Presets: Game | Max),

        new("gaming.game-mode", "Turn on Game Mode", "Gaming",
            "Makes sure Windows Game Mode is on, so games get priority and Windows Update pauses driver installs while you play.",
            "Steadier frame rates while background work is happening.",
            "None for most people; it only acts while a game runs.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [
                User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 1),
                User(@"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, 1),
            ],
            Presets: Game | Max | Bal),

        new("gaming.game-dvr", "Turn off background game recording", "Gaming",
            "Disables Xbox Game Bar's background capture (Game DVR).",
            "Removes a background recording overhead that can lower frame rates on some systems.",
            "Game Bar can no longer record clips or the last few minutes of gameplay.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [
                User(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1),
            ],
            Presets: Saver | Game | Max),

        new("gpu.energy-driver", "Turn off the GPU energy estimation driver", "GPU & graphics",
            "Disables GpuEnergyDrv, which only estimates graphics power use for battery reports.",
            "One less driver running in the background.",
            "Per-app GPU energy figures in battery usage reports disappear.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Service("GpuEnergyDrv", 4, "2")],
            Presets: Max),

        // ================================================================== Power
        new("power.throttling-off", "Turn off power throttling", "Power",
            "Stops Windows from running background apps on efficient (slower) processor states.",
            "Background tools and launchers run at full speed; helps some games with helper processes.",
            "Higher power use and heat, shorter battery life on laptops.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, "not set")],
            Presets: Game | Max),

        new("power.fast-startup", "Turn off Fast Startup", "Power",
            "Makes Shut down a full shutdown instead of a partial hibernation.",
            "Avoids driver problems and lets dual-boot systems access the Windows drive safely.",
            "Cold boots take a few seconds longer.",
            RiskLevel.Medium, TweakLevel.Balanced, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, "1")],
            Presets: Game | Max),

        new("power.hibernation", "Turn off hibernation", "Power",
            "Disables hibernation, which also removes the hiberfil.sys file after a restart.",
            "Frees disk space equal to a large part of your memory.",
            "No Hibernate option and no Fast Startup; laptops cannot hibernate when the battery runs low.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 0, "1")],
            Presets: Max),

        new("power.energy-logging", "Turn off energy usage logging", "Power",
            "Stops Windows recording per-app energy data (tagged energy logging).",
            "Slightly less background disk and CPU activity.",
            "The per-app battery usage list in Settings may stop updating.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [
                Machine(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "DisableTaggedEnergyLogging", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "TelemetryMaxApplication", 0, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "TelemetryMaxTagPerApplication", 0, "not set"),
            ],
            Presets: Bal | Game | Max),

        new("power.usb-selective-suspend", "Keep USB devices fully powered", "Power",
            "Stops Windows from putting idle USB devices into low-power suspend.",
            "Fixes mice, headsets and controllers that lag or disconnect after being idle.",
            "Laptops use more battery.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [new(RegistryHive.LocalMachine, $@"{Services}\USB", "DisableSelectiveSuspend", RegistryValueType.DWord, 1, "not set", RequiresKey: true)],
            Presets: Max),

        // ================================================================== Memory & storage
        new("storage.last-access", "Stop updating last-access times on files", "Memory & storage",
            "Tells NTFS not to write a new “last accessed” time every time a file is read.",
            "Fewer small disk writes, which helps on hard drives and busy SSDs.",
            "Backup or cleanup tools that rely on last-access dates see older dates.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", unchecked((int)0x80000001), "0x80000002 (managed by Windows)")],
            Presets: Everywhere),

        // ================================================================== Network
        new("net.throttling-index", "Turn off multimedia network throttling", "Network",
            "Removes the limit Windows places on non-multimedia network traffic while media plays (NetworkThrottlingIndex).",
            "Downloads and online games are not slowed while audio or video plays.",
            "Very slightly more CPU use under heavy network load.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Machine(SystemProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), "10")],
            Presets: Game | Max),

        new("net.tcp-tuning", "Tune TCP window scaling and port reuse", "Network",
            "Turns on TCP window scaling and timestamps (Tcp1323Opts) and frees closed connections after 30 s instead of 2–4 minutes.",
            "Better throughput on fast connections and fewer exhausted ports for apps that open many connections.",
            "None for most networks.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [
                Machine(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "Tcp1323Opts", 1, "not set"),
                Machine(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpTimedWaitDelay", 30, "not set (120 s)"),
            ],
            Presets: Game | Max),

        // ================================================================== Input
        new("input.mouse-acceleration", "Turn off mouse acceleration", "Input",
            "Disables “Enhance pointer precision” so pointer movement matches hand movement exactly.",
            "Consistent aim in games and precise design work.",
            "The pointer may feel slow until you adjust the mouse speed.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.SignOut,
            [
                UserText(@"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                UserText(@"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                UserText(@"Control Panel\Mouse", "MouseThreshold2", "0", "10"),
            ],
            Presets: Game | Max),

        new("input.accessibility-shortcuts", "Turn off Sticky, Filter and Toggle Keys shortcuts", "Input",
            "Stops pressing Shift five times or holding Shift from popping up accessibility prompts.",
            "No accidental pop-ups in the middle of a game.",
            "The keyboard shortcuts no longer turn these features on; you can still enable them in Settings.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [
                UserText(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"),
                UserText(@"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126"),
                UserText(@"Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62"),
            ],
            Presets: Game | Max),

        new("input.keyboard-delay", "Shorter keyboard repeat delay", "Input",
            "Sets the delay before a held key starts repeating to the shortest value.",
            "Faster key repeat for movement keys and text editing.",
            "Easier to type a repeated character by accident.",
            RiskLevel.Low, TweakLevel.Aggressive, TweakEffect.SignOut,
            [UserText(@"Control Panel\Keyboard", "KeyboardDelay", "0", "1")],
            Presets: Game | Max),

        // ================================================================== Windows & UI
        new("ui.menu-delay", "Make menus open faster", "Windows & UI",
            "Shortens the delay before cascading menus open from 400 ms to 100 ms.",
            "Menus feel snappier.",
            "Menus may open when you only pass over them with the mouse.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [UserText(@"Control Panel\Desktop", "MenuShowDelay", "100", "400")]),

        new("startup.no-delay", "Remove the startup app delay", "Windows & UI",
            "Starts your startup apps right after sign-in instead of waiting a few seconds.",
            "Startup apps are ready sooner after you sign in.",
            "The PC may feel busy for a moment right after sign-in, especially with many startup apps.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, 10000)]),

        new("ui.transparency", "Turn off transparency effects", "Windows & UI",
            "Makes the taskbar, Start and windows opaque.",
            "Slightly less GPU work, noticeable on older or integrated graphics.",
            "Windows looks flatter.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1)],
            Presets: Saver | Game | Max),

        new("ui.window-animations", "Turn off window minimize and maximize animations", "Windows & UI",
            "Windows appear and disappear instantly.",
            "The desktop feels faster.",
            "Transitions are less smooth and it is harder to see where a window went.",
            RiskLevel.Low, TweakLevel.Aggressive, TweakEffect.SignOut,
            [UserText(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1")],
            Presets: Saver | Max),

        new("ui.faster-shutdown", "Close hung apps faster at shutdown", "Windows & UI",
            "Waits 2 s instead of up to 20 s for apps and services to close at shutdown, and treats apps as hung after 1 s instead of 5 s.",
            "Shutdown and restart finish sooner.",
            "An app that is slowly saving its work may be cut off. Windows still asks before closing apps with unsaved work.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                UserText(@"Control Panel\Desktop", "HungAppTimeout", "1000", "5000"),
                UserText(@"Control Panel\Desktop", "WaitToKillAppTimeout", "2000", "20000"),
                MachineText(@"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "2000", "5000"),
            ],
            Presets: Max),

        new("ui.auto-end-tasks", "End unresponsive apps automatically at shutdown", "Windows & UI",
            "Shutdown no longer waits on the “This app is preventing shutdown” screen.",
            "Unattended shutdowns and restarts always complete.",
            "Unsaved work in those apps is lost without a prompt.",
            RiskLevel.High, TweakLevel.Aggressive, TweakEffect.SignOut,
            [UserText(@"Control Panel\Desktop", "AutoEndTasks", "1", "0")],
            ManualOnly: true),

        new("ui.balloon-tips", "Turn off balloon tips and window shake", "Windows & UI",
            "Hides old-style notification balloons and stops shaking a window from minimising all others.",
            "Fewer interruptions and no accidental minimise-all.",
            "Some older apps show their messages only as balloons.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [
                User(Advanced, "EnableBalloonTips", 0, 1),
                User(Advanced, "DisallowShaking", 1, 0),
            ]),

        new("ui.background-apps", "Stop Store apps running in the background", "Windows & UI",
            "Prevents Microsoft Store apps from running when you are not using them.",
            "Less background CPU, memory and battery use.",
            "Apps such as Phone Link, Mail or chat apps may stop showing notifications until opened.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0)],
            Presets: Saver | Max),

        new("windows.suggested-apps", "Stop Windows installing suggested apps", "Windows & UI",
            "Prevents Windows from silently installing promoted apps and games (Candy Crush and similar) after updates.",
            "No surprise apps appearing in Start.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [
                User(ContentDelivery, "PreInstalledAppsEnabled", 0, 1),
                User(ContentDelivery, "PreInstalledAppsEverEnabled", 0, 1),
                User(ContentDelivery, "OemPreInstalledAppsEnabled", 0, 1),
                User(ContentDelivery, "SilentInstalledAppsEnabled", 0, 1),
                User(ContentDelivery, "ContentDeliveryAllowed", 0, 1),
                User(ContentDelivery, "SubscribedContentEnabled", 0, 1),
            ]),

        new("windows.consumer-features", "Turn off Microsoft consumer experiences", "Windows & UI",
            "Sets the policy that stops Windows adding consumer apps and account-based suggestions.",
            "Fewer promoted apps after new user sign-ins.",
            "Windows only fully honours this policy on Enterprise and Education editions.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1, "not set")]),

        new("windows.news-feeds", "Turn off news and interests", "Windows & UI",
            "Sets the policy that turns off News and interests on the taskbar of Windows 10. Windows 11 protects this setting.",
            "No news feed loading in the background.",
            "The taskbar shows no weather and no news.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0, "not set")])
        {
            // Windows 11 has no News and interests. It lets a program make the key, then refuses the value and the clean-up.
            MaximumBuild = 21999,
        },

        // ================================================================== File Explorer
        new("explorer.show-extensions", "Show file extensions", "File Explorer",
            "Shows extensions such as .exe or .pdf in File Explorer.",
            "You can see what a file really is, which helps spot disguised malware like “invoice.pdf.exe”.",
            "File names look slightly longer.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [User(Advanced, "HideFileExt", 0, 1)]),

        new("explorer.sync-provider-ads", "Hide OneDrive promotions in File Explorer", "File Explorer",
            "Stops File Explorer showing sync provider notifications such as OneDrive offers.",
            "A cleaner File Explorer.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [User(Advanced, "ShowSyncProviderNotifications", 0, 1)]),

        new("explorer.classic-context-menu", "Use the full right-click menu", "File Explorer",
            "Shows the full classic context menu directly, without “Show more options”.",
            "All context menu commands in one click.",
            "You lose the compact Windows 11 menu.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.ExplorerRestart,
            [UserText(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", string.Empty, string.Empty, "not set")],
            MinimumBuild: 22000, ManualOnly: true),

        // ================================================================== Start, search and notifications
        new("start.web-search", "Remove web results from Start search", "Start & search",
            "Start menu search shows only local apps, files and settings instead of Bing results.",
            "Faster, more relevant search results; your typing is not sent to Bing.",
            "Searching the web from the Start menu stops working.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, 0)]),

        new("suggestions.start", "Turn off app suggestions in Start", "Start & search",
            "Stops Start from suggesting apps to install.",
            "No promoted apps in Start.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [
                User(ContentDelivery, "SystemPaneSuggestionsEnabled", 0, 1),
                User(ContentDelivery, "SubscribedContent-338388Enabled", 0, 1),
            ]),

        new("suggestions.tips", "Turn off tips and suggestions", "Notifications",
            "Stops Windows from showing tips, tricks and suggestions as notifications.",
            "Fewer interruptions.",
            "You won't see tips about new Windows features.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(ContentDelivery, "SubscribedContent-338389Enabled", 0, 1)]),

        new("suggestions.settings", "Hide suggested content in Settings", "Notifications",
            "Removes suggested content and promotions shown in the Settings app.",
            "A cleaner Settings app without promotions.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [
                User(ContentDelivery, "SubscribedContent-338393Enabled", 0, 1),
                User(ContentDelivery, "SubscribedContent-353694Enabled", 0, 1),
                User(ContentDelivery, "SubscribedContent-353696Enabled", 0, 1),
            ]),

        new("suggestions.lock-screen", "Turn off lock screen tips and ads", "Notifications",
            "Removes fun facts, tips and promotions from the lock screen.",
            "A cleaner lock screen.",
            "Windows Spotlight trivia on the lock screen is hidden.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [
                User(ContentDelivery, "RotatingLockScreenOverlayEnabled", 0, 1),
                User(ContentDelivery, "SubscribedContent-338387Enabled", 0, 1),
            ]),

        // ================================================================== Privacy
        new("privacy.advertising-id", "Turn off the advertising ID", "Privacy",
            "Stops apps from using your advertising ID to personalise ads across apps.",
            "Less cross-app ad tracking.",
            "Ads in apps are less personalised (you still see ads).",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)]),

        new("privacy.tailored-experiences", "Turn off tailored experiences", "Privacy",
            "Stops Microsoft using your diagnostic data for personalised tips, ads and recommendations.",
            "Less profiling based on diagnostic data.",
            "None for most people.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)]),

        new("privacy.inking-typing", "Turn off inking and typing data collection", "Privacy",
            "Stops sending inking and typing samples used to improve Microsoft's language recognition.",
            "Your typing patterns are not sent to Microsoft.",
            "Handwriting and typing suggestions do not learn from Microsoft's improvements as quickly.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Input\TIPC", "Enabled", 0, 1)]),

        new("privacy.activity-history", "Turn off activity history", "Privacy",
            "Sets the policies that stop Windows collecting and uploading your activity history.",
            "Apps and files you open are not recorded in a timeline.",
            "Cross-device “pick up where you left off” stops working.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0, "not set"),
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, "not set"),
                Machine(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, "not set"),
            ]),

        new("privacy.language-list", "Don't share your language list with websites", "Privacy",
            "Stops Windows offering websites your full list of languages.",
            "One less signal websites can use to fingerprint you.",
            "Some websites may not pick your preferred language automatically.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [User(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1, 0)],
            Presets: Bal | Game | Max | Saver),

        new("privacy.office-telemetry", "Turn off Microsoft Office telemetry", "Privacy",
            "Sets Office 2016 and later (including Microsoft 365) to send no optional telemetry or feedback.",
            "Less data sent from Word, Excel, Outlook and the other Office apps.",
            "None for most people. Harmless if Office is not installed.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [
                User(@"Software\Microsoft\Office\Common\ClientTelemetry", "DisableTelemetry", 1, 0),
                User(@"Software\Microsoft\Office\Common\ClientTelemetry", "SendTelemetry", 3, 1),
                User(@"Software\Microsoft\Office\16.0\Common", "qmenable", 0, 1),
                User(@"Software\Microsoft\Office\16.0\Common", "sendcustomerdata", 0, 1),
                User(@"Software\Microsoft\Office\16.0\Common\Feedback", "enabled", 0, 1),
            ]),

        new("privacy.telemetry-required", "Limit diagnostic data to required", "Privacy",
            "Sets the diagnostic data policy to the lowest level your Windows edition allows (Required on Home and Pro).",
            "Less optional diagnostic data sent to Microsoft.",
            "Windows Insider builds and some Feedback Hub features need optional data and stop working.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, "not set")],
            Presets: Saver | Game | Max),

        new("privacy.settings-sync", "Turn off settings sync", "Privacy",
            "Stops Windows syncing themes, passwords, language and other settings to your Microsoft account.",
            "Your settings stay on this PC only.",
            "Settings no longer follow you to other PCs signed in with the same account.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\Accessibility", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\BrowserSettings", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\Credentials", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\DesktopTheme", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\Language", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\Personalization", "Enabled", 0, 1),
                User(@"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\Windows", "Enabled", 0, 1),
            ],
            ManualOnly: true),

        new("privacy.error-reporting", "Turn off Windows Error Reporting", "Privacy",
            "Stops Windows sending crash and hang reports, and turns off the Windows Error Reporting service.",
            "Crash data is not uploaded; no background report processing.",
            "Windows can no longer offer fixes for crashes, and app makers do not learn about the problems you hit.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                Machine(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, "0"),
                Service("WerSvc", 4, "3"),
            ],
            Presets: Max),

        // ================================================================== Services
        new("services.telemetry", "Turn off the telemetry services", "Services",
            "Disables Connected User Experiences and Telemetry (DiagTrack) and the WAP push message routing service.",
            "No background diagnostic data collection or upload.",
            "Feedback Hub and some troubleshooters work less well. Windows Update and security are not affected.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                Service("DiagTrack", 4, "2"),
                Service("dmwappushservice", 4, "3"),
            ],
            Presets: Saver | Game | Max),

        new("services.maps", "Turn off Downloaded Maps Manager", "Services",
            "Disables the service that updates offline maps for the Maps app.",
            "One less background service checking for map updates.",
            "Offline maps in the Maps app are no longer updated.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Service("MapsBroker", 4, "2")],
            Presets: Saver | Game | Max),

        new("services.compatibility-assistant", "Turn off Program Compatibility Assistant", "Services",
            "Disables the service that watches programs for known compatibility problems.",
            "One less background service monitoring program launches.",
            "Windows no longer offers compatibility fixes for old programs automatically.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Service("PcaSvc", 4, "2")],
            Presets: Max),

        new("services.xbox", "Turn off Xbox services", "Services",
            "Disables Xbox Live sign-in, cloud saves, networking and the Xbox accessory service.",
            "Fewer background services if you never use Xbox features.",
            "Game Pass and Xbox app sign-in, cloud saves and some Xbox controller features stop working.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                Service("XblAuthManager", 4, "3"),
                Service("XblGameSave", 4, "3"),
                Service("XboxNetApiSvc", 4, "3"),
                Service("XboxGipSvc", 4, "3"),
            ],
            ManualOnly: true),

        new("services.printing", "Turn off printing services", "Services",
            "Disables the Print Spooler and printer notifications.",
            "Removes a service with a history of security problems if you never print.",
            "You cannot print at all, including to PDF, until you undo this.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                Service("Spooler", 4, "2"),
                Service("PrintNotify", 4, "3"),
            ],
            ManualOnly: true),

        new("services.bluetooth", "Turn off Bluetooth services", "Services",
            "Disables the Bluetooth support, audio gateway and remote control services.",
            "Fewer background services on PCs without Bluetooth devices.",
            "Bluetooth mice, keyboards, headphones and phones stop working.",
            RiskLevel.High, TweakLevel.Aggressive, TweakEffect.Restart,
            [
                Service("bthserv", 4, "3"),
                Service("BTAGService", 4, "3"),
                Service("BthAvctpSvc", 4, "3"),
            ],
            ManualOnly: true),

        new("services.scanners", "Turn off scanner and camera import (WIA)", "Services",
            "Disables Windows Image Acquisition, used by scanners and some cameras.",
            "One less service if you have no scanner.",
            "Scanners and “Import from camera” stop working.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Service("stisvc", 4, "3")],
            ManualOnly: true),
    ];

    public static IReadOnlyList<string> Categories { get; } = All.Select(t => t.Category).Distinct().ToList();

    public static IEnumerable<TweakDefinition> ForLevel(TweakLevel level) => All.Where(t => t.Level <= level);

    public static IEnumerable<TweakDefinition> ForPreset(TweakPreset preset) => All.Where(t => t.IsIn(preset));

    public static string PresetName(TweakPreset preset) => preset switch
    {
        TweakPreset.PowerSaver => "Power Saver",
        TweakPreset.Balanced => "Balanced",
        TweakPreset.Gaming => "Gaming",
        TweakPreset.ExtremePerformance => "Extreme Performance",
        _ => "Custom",
    };

    public static string PresetDescription(TweakPreset preset) => preset switch
    {
        TweakPreset.PowerSaver => "Less background activity and visual effects for longer battery life.",
        TweakPreset.Balanced => "Privacy, fewer ads and small speed-ups with no real downsides.",
        TweakPreset.Gaming => "Balanced plus scheduling, GPU, network and input tweaks for games.",
        TweakPreset.ExtremePerformance => "Everything that helps speed, including tweaks that cost battery or features.",
        _ => string.Empty,
    };
}
