using avgstef.Core.Debloat;

namespace avgstef.Modules.Debloat;

/// <summary>
/// Preinstalled Store apps avgstef recommends removing, by preset, and the packages it never removes.
/// Removal is per user (Remove-AppxPackage); these apps can be reinstalled from the Microsoft Store.
/// </summary>
public static class BloatCatalog
{
    public static IReadOnlyList<BloatDefinition> Recommendations { get; } =
    [
        // Minimal: promotional or rarely used apps that are easy to get back.
        new("Microsoft.BingNews", "Microsoft News", "News & info", BloatLevel.Minimal, "News feed app."),
        new("Microsoft.BingWeather", "Weather", "News & info", BloatLevel.Minimal, "Weather app; weather also appears in Widgets."),
        new("Microsoft.GetHelp", "Get Help", "Microsoft extras", BloatLevel.Minimal, "Support chat app."),
        new("Microsoft.Getstarted", "Tips", "Microsoft extras", BloatLevel.Minimal, "Windows tips app."),
        new("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Games", BloatLevel.Minimal, "Card games with ads."),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office) hub", "Microsoft extras", BloatLevel.Minimal, "Launcher that promotes Microsoft 365; installed Office apps are not affected."),
        new("Microsoft.WindowsFeedbackHub", "Feedback Hub", "Microsoft extras", BloatLevel.Minimal, "Sends feedback to Microsoft."),
        new("Microsoft.People", "People", "Microsoft extras", BloatLevel.Minimal, "Contacts app (Windows 10)."),
        new("Microsoft.SkypeApp", "Skype", "Communication", BloatLevel.Minimal, "Skype has been retired by Microsoft."),
        new("Microsoft.Microsoft3DViewer", "3D Viewer", "Microsoft extras", BloatLevel.Minimal, "3D model viewer."),
        new("Microsoft.MixedReality.Portal", "Mixed Reality Portal", "Microsoft extras", BloatLevel.Minimal, "Only needed for Windows Mixed Reality headsets."),
        new("Microsoft.MSPaint", "Paint 3D", "Microsoft extras", BloatLevel.Minimal, "Paint 3D, not the classic Paint app."),
        new("Microsoft.549981C3F5F10", "Cortana", "Microsoft extras", BloatLevel.Minimal, "Cortana has been retired by Microsoft."),
        new("Clipchamp.Clipchamp", "Clipchamp", "Media", BloatLevel.Minimal, "Online video editor."),
        new("king.com.*", "King games (Candy Crush…)", "Games", BloatLevel.Minimal, "Sponsored games."),
        new("SpotifyAB.SpotifyMusic", "Spotify (preinstalled)", "Media", BloatLevel.Minimal, "Sponsored install; you can install Spotify again anytime."),
        new("Disney.*", "Disney+ (preinstalled)", "Media", BloatLevel.Minimal, "Sponsored install."),
        new("Microsoft.ZuneVideo", "Movies & TV", "Media", BloatLevel.Minimal, "Video store and player; other players handle local videos."),

        // Balanced: useful to some people.
        new("Microsoft.WindowsMaps", "Maps", "Microsoft extras", BloatLevel.Balanced, "Offline maps app."),
        new("Microsoft.Todos", "Microsoft To Do", "Productivity", BloatLevel.Balanced, "Task list synced with your Microsoft account."),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", "Productivity", BloatLevel.Balanced, "Desktop automation tool."),
        new("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family Safety", "Microsoft extras", BloatLevel.Balanced, "Keep it if you use parental controls."),
        new("Microsoft.YourPhone", "Phone Link", "Communication", BloatLevel.Balanced, "Connects an Android phone or iPhone to the PC."),
        new("MicrosoftTeams", "Microsoft Teams (personal)", "Communication", BloatLevel.Balanced, "Teams for personal accounts."),
        new("MSTeams", "Microsoft Teams", "Communication", BloatLevel.Balanced, "Keep it if your work or school uses Teams."),
        new("Microsoft.WindowsSoundRecorder", "Sound Recorder", "Media", BloatLevel.Balanced, "Simple audio recorder."),
        new("Microsoft.OutlookForWindows", "Outlook (new)", "Communication", BloatLevel.Balanced, "New Outlook mail app."),
        new("Microsoft.Copilot", "Copilot", "Microsoft extras", BloatLevel.Balanced, "Microsoft's AI assistant app."),
        new("Microsoft.BingSearch", "Bing Search", "Microsoft extras", BloatLevel.Balanced, "Bing search app."),

        // Aggressive: commonly used apps; removing them is for people who know they will not need them.
        new("Microsoft.GamingApp", "Xbox app", "Gaming", BloatLevel.Aggressive, "Needed for Xbox PC Game Pass games."),
        new("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "Gaming", BloatLevel.Aggressive, "Overlay for capture, performance and chat in games."),
        new("Microsoft.ZuneMusic", "Media Player", "Media", BloatLevel.Aggressive, "Windows 11's default music and video player."),
        new("Microsoft.WindowsCamera", "Camera", "Media", BloatLevel.Aggressive, "Webcam app; other apps can still use the camera."),
        new("Microsoft.WindowsAlarms", "Clock", "Productivity", BloatLevel.Aggressive, "Alarms, timers and Focus sessions."),
        new("Microsoft.Windows.Photos", "Photos", "Media", BloatLevel.Aggressive, "Default image viewer; install another viewer first."),
        new("Microsoft.WindowsCommunicationsApps", "Mail and Calendar", "Communication", BloatLevel.Aggressive, "Legacy Mail and Calendar apps."),
    ];

    /// <summary>Never removed by avgstef: the Store, Defender's interface, WinGet, sign-in and shell components, runtimes.</summary>
    public static IReadOnlyList<(string Pattern, string Reason)> Protected { get; } =
    [
        ("Microsoft.WindowsStore", "Microsoft Store: needed to install and restore apps"),
        ("Microsoft.StorePurchaseApp", "Required by the Microsoft Store"),
        ("Microsoft.Services.Store.Engagement", "Required by the Microsoft Store"),
        ("Microsoft.DesktopAppInstaller", "App Installer: provides WinGet, which avgstef uses to install and update apps"),
        ("Microsoft.SecHealthUI", "Windows Security (Defender) interface"),
        ("Microsoft.Windows.SecHealthUI", "Windows Security (Defender) interface"),
        ("Microsoft.XboxIdentityProvider", "Xbox sign-in used by many PC games"),
        ("Microsoft.Xbox.TCUI", "Xbox component that games depend on"),
        ("Microsoft.AAD.BrokerPlugin", "Work or school account sign-in"),
        ("Microsoft.AccountsControl", "Account sign-in"),
        ("Microsoft.LockApp", "Lock screen"),
        ("Microsoft.Windows.*", "Windows shell component"),
        ("MicrosoftWindows.*", "Windows shell component"),
        ("windows.immersivecontrolpanel", "Settings app"),
        ("Microsoft.Win32WebViewHost", "Windows component"),
        ("Microsoft.UI.Xaml.*", "App runtime other apps depend on"),
        ("Microsoft.VCLibs.*", "App runtime other apps depend on"),
        ("Microsoft.NET.*", "App runtime other apps depend on"),
        ("Microsoft.WindowsAppRuntime.*", "App runtime other apps depend on"),
        ("Microsoft.WebpImageExtension", "Image format support"),
        ("Microsoft.HEIFImageExtension", "Image format support"),
        ("Microsoft.VP9VideoExtensions", "Video format support"),
        ("Microsoft.WebMediaExtensions", "Media format support"),
    ];

    public static BloatDefinition? FindRecommendation(string packageName)
        => Recommendations.FirstOrDefault(r => r.Matches(packageName));

    public static string? FindProtectionReason(string packageName)
    {
        // Explicit recommendations win over broad "Microsoft.Windows.*" patterns (e.g. Photos, Camera).
        if (FindRecommendation(packageName) is not null)
        {
            return null;
        }

        foreach (var (pattern, reason) in Protected)
        {
            var match = pattern.EndsWith('*')
                ? packageName.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
                : string.Equals(packageName, pattern, StringComparison.OrdinalIgnoreCase);
            if (match)
            {
                return reason;
            }
        }

        return null;
    }
}
