using avgstef.Core.Optimization;

namespace avgstef.Modules.Optimization;

/// <summary>Tweaks added in avgstef 2.1. All of them are settings or policies that Windows, Edge or Chrome read themselves.</summary>
public static partial class TweakCatalog
{
    private const string EdgePolicies = @"SOFTWARE\Policies\Microsoft\Edge";
    private const string ChromePolicies = @"SOFTWARE\Policies\Google\Chrome";
    private const string UpdatePolicies = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string SystemPolicies = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    private static IEnumerable<TweakDefinition> MoreTweaks() =>
    [
        // ================================================================== Gaming
        new("gaming.xbox-button", "Stop the Xbox button from opening Game Bar", "Gaming",
            "The Xbox button on a controller no longer opens the Game Bar (UseNexusForGameBarEnabled).",
            "No Game Bar on top of your game when you press the button by accident.",
            "Open the Game Bar with Win + G instead.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(@"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, 1)],
            Presets: Game | Max),

        new("gaming.voice-ducking", "Keep the game loud during voice chat", "Gaming",
            "Stops Windows from turning other sounds down while a call or voice chat is active (Sound > Communications > Do nothing).",
            "The game keeps its volume when somebody talks on Discord or Teams.",
            "You may have to lower the game yourself during calls.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.SignOut,
            [User(@"Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 3, 1)],
            Presets: Bal | Game | Max),

        // ================================================================== Browsers in the background
        new("background.edge", "Stop Edge running in the background", "Background apps",
            "Turns off Edge's startup boost and its background mode with Microsoft's own policies.",
            "Edge no longer loads with Windows or stays in memory after you close it.",
            "Edge opens a little slower the first time and shows “managed by your organisation”.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [
                Machine(EdgePolicies, "StartupBoostEnabled", 0, "not set"),
                Machine(EdgePolicies, "BackgroundModeEnabled", 0, "not set"),
            ],
            Presets: Everywhere),

        new("background.chrome", "Stop Chrome running in the background", "Background apps",
            "Turns off Chrome's background mode with Google's own policy.",
            "Chrome really ends when you close its last window.",
            "Chrome shows “managed by your organisation”. Its extensions do not run while it is closed.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [Machine(ChromePolicies, "BackgroundModeEnabled", 0, "not set")],
            Presets: Saver | Game | Max),

        new("background.unused-services", "Turn off services almost nobody uses", "Background apps",
            "Disables the Windows Insider, Retail Demo and Fax services.",
            "Fewer services that can start by themselves.",
            "No Windows Insider builds and no faxing from this PC.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Restart,
            [Service("wisvc", 4, "3"), Service("RetailDemo", 4, "3"), Service("Fax", 4, "3")],
            Presets: Bal | Game | Max),

        new("background.search-index", "Turn off the search index", "Background apps",
            "Disables Windows Search, the service that reads your files to build the index.",
            "No indexing in the background, which helps on slow hard drives.",
            "Searching in Explorer and Outlook gets much slower and searching inside files stops.",
            RiskLevel.Medium, TweakLevel.Aggressive, TweakEffect.Restart,
            [Service("WSearch", 4, "2")],
            ManualOnly: true),

        // ================================================================== AI
        new("ai.copilot", "Turn off Copilot", "AI features",
            "Turns off Windows Copilot with Microsoft's own policy (TurnOffWindowsCopilot).",
            "No Copilot button and no Copilot process.",
            "The separate Copilot app from the Store is not affected; remove it in Tune, Preinstalled apps.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [User(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, 0)],
            MinimumBuild: 22621, Presets: Bal | Game | Max),

        new("ai.recall", "Turn off Recall snapshots", "AI features",
            "Stops Windows from saving pictures of your screen for Recall (DisableAIDataAnalysis).",
            "No screenshots of what you do are stored on this PC.",
            "Recall cannot find anything any more.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, "not set")],
            MinimumBuild: 26100, Presets: Everywhere),

        // ================================================================== Windows Update
        new("update.no-peer-uploads", "Stop sharing updates with other PCs", "Windows Update",
            "Windows downloads updates only from Microsoft and no longer sends them to other PCs (DODownloadMode 0).",
            "Your upload stays free, which keeps the ping steady.",
            "Several PCs at home each download their own updates.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, "not set")],
            Presets: Everywhere),

        new("update.no-forced-restart", "No restart for updates while you are signed in", "Windows Update",
            "Windows does not restart by itself to finish updates while somebody is signed in.",
            "No restart in the middle of a game or a render.",
            "Security updates wait until you restart yourself. Do it now and then.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [Machine($@"{UpdatePolicies}\AU", "NoAutoRebootWithLoggedOnUsers", 1, "not set")],
            ManualOnly: true, Caution: "Security updates only finish after a restart. If you never restart, the PC stays open to known attacks."),

        new("update.keep-my-drivers", "Keep Windows Update away from my drivers", "Windows Update",
            "Leaves drivers out of the regular Windows updates (ExcludeWUDriversInQualityUpdate).",
            "Windows no longer replaces your graphics driver with an older one.",
            "You update drivers yourself, for example on the Drivers page.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.Immediate,
            [Machine(UpdatePolicies, "ExcludeWUDriversInQualityUpdate", 1, "not set")],
            ManualOnly: true, Caution: "Fixes for security holes in drivers no longer arrive by themselves. Check the Drivers page now and then."),

        // ================================================================== Start & search
        new("search.highlights", "Remove pictures and news from the search box", "Start & search",
            "Turns off search highlights (IsDynamicSearchBoxEnabled).",
            "Search opens clean and loads less from the internet.",
            "No daily pictures or facts in search.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.ExplorerRestart,
            [User(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1)],
            Presets: Everywhere),

        // ================================================================== Privacy
        new("privacy.app-launches", "Stop counting which apps you start", "Privacy",
            "Windows no longer remembers how often you open each program (Start_TrackProgs).",
            "Less data about how you use your PC.",
            "The Start menu cannot show your most used apps.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.ExplorerRestart,
            [User(Advanced, "Start_TrackProgs", 0, 1)],
            ManualOnly: true),

        new("privacy.feedback", "Stop Windows asking for feedback", "Privacy",
            "Sets how often Windows asks what you think of it to never.",
            "No feedback pop-ups.",
            "None.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, 1)],
            Presets: Everywhere),

        // ================================================================== Windows & UI
        new("ui.end-task", "End a frozen app from the taskbar", "Windows & UI",
            "Adds “End task” to the right-click menu of apps in the taskbar.",
            "Close a frozen game without opening Task Manager.",
            "End task closes at once, without asking to save.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [User($@"{Advanced}\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0)],
            MinimumBuild: 22631, Presets: Bal | Game | Max),

        new("ui.taskbar-animations", "Turn off taskbar animations", "Windows & UI",
            "Buttons in the taskbar appear and disappear without moving.",
            "The desktop feels a little quicker on slow PCs.",
            "The taskbar looks plainer.",
            RiskLevel.Low, TweakLevel.Aggressive, TweakEffect.ExplorerRestart,
            [User(Advanced, "TaskbarAnimations", 0, 1)],
            Presets: Saver | Max),

        new("ui.hover-delay", "Show previews and tips faster", "Windows & UI",
            "Shortens the time the mouse has to rest on something from 400 to 100 ms (MouseHoverTime).",
            "Previews in the taskbar and tips show up sooner.",
            "They can also appear when you did not want them.",
            RiskLevel.Low, TweakLevel.Balanced, TweakEffect.SignOut,
            [UserText(@"Control Panel\Mouse", "MouseHoverTime", "100", "400")],
            Presets: Game | Max),

        new("ui.wallpaper-quality", "Show the wallpaper in full quality", "Windows & UI",
            "Windows stops shrinking JPEG wallpapers to 85% quality (JPEGImportQuality).",
            "No blocks or stripes in dark or smooth pictures. Set your wallpaper again afterwards.",
            "A few more megabytes of memory.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.SignOut,
            [User(@"Control Panel\Desktop", "JPEGImportQuality", 100, 85)],
            Presets: Game | Max),

        new("startup.sound", "Turn off the startup sound", "Windows & UI",
            "Windows starts without its sound.",
            "A quiet start.",
            "None.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound", 1, "0")],
            ManualOnly: true),

        new("startup.first-sign-in", "Skip the welcome animation for new accounts", "Windows & UI",
            "New accounts go straight to the desktop instead of “Hi, we're getting things ready”.",
            "The first sign-in of a new account is shorter.",
            "None.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(SystemPolicies, "EnableFirstLogonAnimation", 0, "1")],
            ManualOnly: true),

        // ================================================================== Troubleshooting
        new("help.verbose-status", "Show what Windows does while starting and stopping", "Troubleshooting",
            "Shows each step instead of “Please wait” (VerboseStatus).",
            "You see which step hangs when a start or shutdown is slow.",
            "More text on the screen.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(SystemPolicies, "VerboseStatus", 1, "not set")],
            ManualOnly: true),

        new("help.crash-details", "Show details on a blue screen", "Troubleshooting",
            "Adds the technical values to the crash screen (DisplayParameters).",
            "Easier to find the driver or part behind a crash, for example after overclocking.",
            "None.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\CrashControl", "DisplayParameters", 1, "not set")],
            Presets: Game | Max),

        new("files.long-paths", "Allow long file paths", "Troubleshooting",
            "Lifts the limit of 260 characters for programs that support it (LongPathsEnabled).",
            "Mods, backups and projects with deep folders stop failing.",
            "Old programs still cannot open such files.",
            RiskLevel.Low, TweakLevel.Safe, TweakEffect.Restart,
            [Machine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, "0")],
            Presets: Game | Max),
    ];
}
