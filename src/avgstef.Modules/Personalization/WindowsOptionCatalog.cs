using avgstef.Core.Optimization;
using avgstef.Core.Personalization;

namespace avgstef.Modules.Personalization;

/// <summary>
/// The Windows appearance options avgstef can change. All are per-user (HKCU) values documented by Windows' own
/// Settings app; nothing machine-wide and nothing that touches security. Transparency and file extensions live in
/// Optimization instead, so the same value is never managed in two places.
/// </summary>
public static class WindowsOptionCatalog
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Dwm = @"Software\Microsoft\Windows\DWM";
    private const string Search = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string DesktopIcons = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    public const int Windows11 = 22000;
    public const int Windows11_22H2 = 22621;

    public static IReadOnlyList<WindowsOption> All { get; } =
    [
        // ------------------------------------------------------------------ Theme
        Toggle("theme.apps", "App mode", WindowsOptionCategory.Theme, "Light or dark backgrounds in apps that follow Windows.", "Icon.Brush",
            ("dark", "Dark", Personalize, "AppsUseLightTheme", 0, false), ("light", "Light", Personalize, "AppsUseLightTheme", 1, true)),
        Toggle("theme.windows", "Windows mode", WindowsOptionCategory.Theme, "Light or dark taskbar, Start and system menus.", "Icon.Monitor",
            ("dark", "Dark", Personalize, "SystemUsesLightTheme", 0, false), ("light", "Light", Personalize, "SystemUsesLightTheme", 1, true)),
        Toggle("theme.accent-taskbar", "Accent on Start and taskbar", WindowsOptionCategory.Theme, "Tints Start and the taskbar with your Windows accent colour.", "Icon.Sparkle",
            ("on", "On", Personalize, "ColorPrevalence", 1, false), ("off", "Off", Personalize, "ColorPrevalence", 0, true)) with
        {
            Note = "Windows only shows this with Windows mode set to Dark.",
        },
        Toggle("theme.accent-titlebars", "Accent on title bars", WindowsOptionCategory.Theme, "Colours window title bars and borders with your accent.", "Icon.Grid",
            ("on", "On", Dwm, "ColorPrevalence", 1, false), ("off", "Off", Dwm, "ColorPrevalence", 0, true)),

        // ------------------------------------------------------------------ Taskbar
        Toggle("taskbar.alignment", "Taskbar alignment", WindowsOptionCategory.Taskbar, "Centre the taskbar icons or keep them on the left.", "Icon.Dashboard",
            ("left", "Left", Advanced, "TaskbarAl", 0, false), ("center", "Centre", Advanced, "TaskbarAl", 1, true)) with
        {
            MinimumBuild = Windows11,
        },
        new("taskbar.search", "Search on the taskbar", WindowsOptionCategory.Taskbar, "How the search button looks on the taskbar.", "Icon.Search",
            TweakEffect.Immediate,
            [
                Choice("hidden", "Hidden", Search, "SearchboxTaskbarMode", 0),
                Choice("icon", "Icon", Search, "SearchboxTaskbarMode", 1),
                Choice("box", "Search box", Search, "SearchboxTaskbarMode", 2, isDefault: true),
            ]),
        Toggle("taskbar.taskview", "Task view button", WindowsOptionCategory.Taskbar, "The virtual desktops button next to search.", "Icon.Grid",
            ("show", "Show", Advanced, "ShowTaskViewButton", 1, true), ("hide", "Hide", Advanced, "ShowTaskViewButton", 0, false)),
        Toggle("taskbar.widgets", "Widgets button", WindowsOptionCategory.Taskbar, "News and weather widgets on the taskbar.", "Icon.Sparkle",
            ("show", "Show", Advanced, "TaskbarDa", 1, true), ("hide", "Hide", Advanced, "TaskbarDa", 0, false)) with
        {
            MinimumBuild = Windows11,
            Note = "Some Windows 11 versions protect this setting. If Windows refuses, avgstef says so and changes nothing.",
        },
        new("taskbar.combine", "Combine taskbar buttons", WindowsOptionCategory.Taskbar, "Group windows of the same app into one button.", "Icon.Package",
            TweakEffect.ExplorerRestart,
            [
                Choice("always", "Always", Advanced, "TaskbarGlomLevel", 0, isDefault: true),
                Choice("when-full", "When full", Advanced, "TaskbarGlomLevel", 1),
                Choice("never", "Never", Advanced, "TaskbarGlomLevel", 2),
            ]),
        Toggle("taskbar.seconds", "Seconds in the clock", WindowsOptionCategory.Taskbar, "Show seconds in the taskbar clock.", "Icon.Clock",
            ("show", "Show", Advanced, "ShowSecondsInSystemClock", 1, false), ("hide", "Hide", Advanced, "ShowSecondsInSystemClock", 0, true)) with
        {
            MinimumBuild = Windows11_22H2,
        },

        // ------------------------------------------------------------------ Start
        new("start.layout", "Start layout", WindowsOptionCategory.Start, "Balance between pinned apps and recommendations.", "Icon.Home",
            TweakEffect.Immediate,
            [
                Choice("more-pins", "More pins", Advanced, "Start_Layout", 1),
                Choice("default", "Default", Advanced, "Start_Layout", 0, isDefault: true),
                Choice("more-recommendations", "More recommendations", Advanced, "Start_Layout", 2),
            ],
            MinimumBuild: Windows11_22H2),
        Toggle("start.recent", "Recent files in Start", WindowsOptionCategory.Start, "Recently opened items in Start, Jump Lists and File Explorer.", "Icon.Clock",
            ("show", "Show", Advanced, "Start_TrackDocs", 1, true), ("hide", "Hide", Advanced, "Start_TrackDocs", 0, false)),

        // ------------------------------------------------------------------ File Explorer
        new("explorer.launch", "Open File Explorer to", WindowsOptionCategory.FileExplorer, "The first page File Explorer shows.", "Icon.Folder",
            TweakEffect.Immediate,
            [
                Choice("this-pc", "This PC", Advanced, "LaunchTo", 1),
                Choice("home", "Home", Advanced, "LaunchTo", 2, isDefault: true),
            ]),
        Toggle("explorer.hidden", "Hidden files", WindowsOptionCategory.FileExplorer, "Show files and folders marked as hidden.", "Icon.Search",
            ("show", "Show", Advanced, "Hidden", 1, false), ("hide", "Hide", Advanced, "Hidden", 2, true)),
        Toggle("explorer.compact", "Compact view", WindowsOptionCategory.FileExplorer, "Less spacing between items in File Explorer.", "Icon.Sliders",
            ("on", "On", Advanced, "UseCompactMode", 1, false), ("off", "Off", Advanced, "UseCompactMode", 0, true)),
        Toggle("explorer.checkboxes", "Item check boxes", WindowsOptionCategory.FileExplorer, "Check boxes for selecting files without the keyboard.", "Icon.Check",
            ("on", "On", Advanced, "AutoCheckSelect", 1, false), ("off", "Off", Advanced, "AutoCheckSelect", 0, true)),

        // ------------------------------------------------------------------ Desktop
        Toggle("desktop.this-pc", "This PC icon", WindowsOptionCategory.Desktop, "The This PC (Computer) icon on the desktop.", "Icon.Monitor",
            ("show", "Show", DesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 0, false), ("hide", "Hide", DesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 1, true)),
        Toggle("desktop.recycle-bin", "Recycle Bin icon", WindowsOptionCategory.Desktop, "The Recycle Bin icon on the desktop.", "Icon.Trash",
            ("show", "Show", DesktopIcons, "{645FF040-5081-101B-9F08-00AA002F954E}", 0, true), ("hide", "Hide", DesktopIcons, "{645FF040-5081-101B-9F08-00AA002F954E}", 1, false)),
        Toggle("desktop.user-files", "Your files icon", WindowsOptionCategory.Desktop, "Your user folder on the desktop.", "Icon.Folder",
            ("show", "Show", DesktopIcons, "{59031a47-3f72-44a7-89c5-5595fe6b30ee}", 0, false), ("hide", "Hide", DesktopIcons, "{59031a47-3f72-44a7-89c5-5595fe6b30ee}", 1, true)),
        Toggle("desktop.network", "Network icon", WindowsOptionCategory.Desktop, "The Network icon on the desktop.", "Icon.Plug",
            ("show", "Show", DesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", 0, false), ("hide", "Hide", DesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", 1, true)),
    ];

    public static WindowsOption? Find(string id) => All.FirstOrDefault(o => o.Id == id);

    public static string CategoryTitle(WindowsOptionCategory category) => category switch
    {
        WindowsOptionCategory.Theme => "Theme",
        WindowsOptionCategory.Taskbar => "Taskbar",
        WindowsOptionCategory.Start => "Start",
        WindowsOptionCategory.FileExplorer => "File Explorer",
        _ => "Desktop",
    };

    public static string CategoryIcon(WindowsOptionCategory category) => category switch
    {
        WindowsOptionCategory.Theme => "Icon.Brush",
        WindowsOptionCategory.Taskbar => "Icon.Dashboard",
        WindowsOptionCategory.Start => "Icon.Home",
        WindowsOptionCategory.FileExplorer => "Icon.Folder",
        _ => "Icon.Monitor",
    };

    /// <summary>Ready-made profiles. They list only the options they care about; everything else is left alone.</summary>
    public static IReadOnlyList<PersonalizationProfile> BuiltInProfiles { get; } =
    [
        new("Windows defaults",
            All.Where(o => o.DefaultChoice is not null).ToDictionary(o => o.Id, o => o.DefaultChoice!.Id),
            null, DateTimeOffset.MinValue, IsBuiltIn: true,
            Description: "Every option back to how Windows ships."),
        new("Night mode",
            new Dictionary<string, string>
            {
                ["theme.apps"] = "dark",
                ["theme.windows"] = "dark",
                ["theme.accent-taskbar"] = "on",
                ["theme.accent-titlebars"] = "on",
            },
            null, DateTimeOffset.MinValue, IsBuiltIn: true,
            Description: "Dark everywhere with accent-tinted taskbar and title bars."),
        new("Focused",
            new Dictionary<string, string>
            {
                ["taskbar.search"] = "icon",
                ["taskbar.taskview"] = "hide",
                ["taskbar.widgets"] = "hide",
                ["start.layout"] = "more-pins",
                ["start.recent"] = "hide",
            },
            null, DateTimeOffset.MinValue, IsBuiltIn: true,
            Description: "A quieter taskbar and Start with fewer distractions."),
        new("Classic",
            new Dictionary<string, string>
            {
                ["taskbar.alignment"] = "left",
                ["taskbar.combine"] = "never",
                ["explorer.launch"] = "this-pc",
                ["desktop.this-pc"] = "show",
                ["desktop.recycle-bin"] = "show",
            },
            null, DateTimeOffset.MinValue, IsBuiltIn: true,
            Description: "Left taskbar, labelled buttons, This PC everywhere."),
        new("Power user",
            new Dictionary<string, string>
            {
                ["explorer.hidden"] = "show",
                ["explorer.compact"] = "on",
                ["explorer.launch"] = "this-pc",
                ["taskbar.seconds"] = "show",
                ["desktop.this-pc"] = "show",
            },
            null, DateTimeOffset.MinValue, IsBuiltIn: true,
            Description: "Hidden files, compact File Explorer and seconds in the clock."),
    ];

    private static WindowsOptionChoice Choice(string id, string label, string key, string name, int value, bool isDefault = false)
        => new(id, label, [new OptionSetting(key, name, value)], isDefault);

    private static WindowsOption Toggle(
        string id,
        string title,
        WindowsOptionCategory category,
        string description,
        string icon,
        (string Id, string Label, string Key, string Name, int Value, bool IsDefault) first,
        (string Id, string Label, string Key, string Name, int Value, bool IsDefault) second)
        => new(id, title, category, description, icon, TweakEffect.Immediate,
        [
            Choice(first.Id, first.Label, first.Key, first.Name, first.Value, first.IsDefault),
            Choice(second.Id, second.Label, second.Key, second.Name, second.Value, second.IsDefault),
        ]);
}
