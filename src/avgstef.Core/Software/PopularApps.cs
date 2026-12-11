namespace avgstef.Core.Software;

public enum AppCategory
{
    Browsers,
    Development,
    Gaming,
    Productivity,
    Multimedia,
    Communication,
    Security,
    Utilities,
    HardwareTools,
}

/// <summary>A curated, well-known app with its WinGet package id.</summary>
/// <param name="Homepage">The publisher's official website, used only to fetch the app's icon (optional, can be turned off).</param>
public sealed record CatalogApp(string Id, string Name, AppCategory Category, string Description, string? Homepage = null)
{
    public WinGetPackage ToPackage() => new(Name, Id, null, null, "winget");
}

/// <summary>
/// The Discover catalog: popular apps people commonly install on a new PC, by category.
/// Ids are WinGet package identifiers from the community repository. Installing still goes through
/// <c>winget install --id &lt;id&gt; --exact</c>, so a renamed or removed package fails visibly instead of installing something else.
/// </summary>
public static class PopularApps
{
    public static IReadOnlyList<CatalogApp> All { get; } =
    [
        new("Mozilla.Firefox", "Firefox", AppCategory.Browsers, "Fast, private browser by Mozilla", "https://www.mozilla.org/firefox/"),
        new("Google.Chrome", "Google Chrome", AppCategory.Browsers, "Google's web browser", "https://www.google.com/chrome/"),
        new("Brave.Brave", "Brave", AppCategory.Browsers, "Privacy browser with built-in ad blocking", "https://brave.com/"),
        new("Vivaldi.Vivaldi", "Vivaldi", AppCategory.Browsers, "Highly customizable browser", "https://vivaldi.com/"),
        new("Opera.Opera", "Opera", AppCategory.Browsers, "Browser with built-in VPN and sidebar apps", "https://www.opera.com/"),

        new("Microsoft.VisualStudioCode", "Visual Studio Code", AppCategory.Development, "Lightweight code editor", "https://code.visualstudio.com/"),
        new("Git.Git", "Git", AppCategory.Development, "Distributed version control", "https://git-scm.com/"),
        new("Microsoft.WindowsTerminal", "Windows Terminal", AppCategory.Development, "Modern terminal with tabs", null),
        new("Microsoft.PowerShell", "PowerShell 7", AppCategory.Development, "Cross-platform shell and scripting", null),
        new("OpenJS.NodeJS.LTS", "Node.js LTS", AppCategory.Development, "JavaScript runtime, long-term support", "https://nodejs.org/"),
        new("Python.Python.3.13", "Python 3.13", AppCategory.Development, "Python interpreter", "https://www.python.org/"),
        new("Notepad++.Notepad++", "Notepad++", AppCategory.Development, "Fast text and code editor", "https://notepad-plus-plus.org/"),
        new("Docker.DockerDesktop", "Docker Desktop", AppCategory.Development, "Containers on Windows", "https://www.docker.com/"),

        new("Valve.Steam", "Steam", AppCategory.Gaming, "The largest PC game store", "https://store.steampowered.com/"),
        new("EpicGames.EpicGamesLauncher", "Epic Games Launcher", AppCategory.Gaming, "Epic Games Store and Unreal Engine", "https://store.epicgames.com/"),
        new("GOG.Galaxy", "GOG Galaxy", AppCategory.Gaming, "DRM-free games and library", "https://www.gog.com/"),
        new("ElectronicArts.EADesktop", "EA app", AppCategory.Gaming, "Electronic Arts games", "https://www.ea.com/"),
        new("Ubisoft.Connect", "Ubisoft Connect", AppCategory.Gaming, "Ubisoft games and rewards", "https://www.ubisoft.com/"),

        new("TheDocumentFoundation.LibreOffice", "LibreOffice", AppCategory.Productivity, "Free office suite", "https://www.libreoffice.org/"),
        new("Notion.Notion", "Notion", AppCategory.Productivity, "Notes, docs and projects", "https://www.notion.com/"),
        new("Obsidian.Obsidian", "Obsidian", AppCategory.Productivity, "Markdown knowledge base", "https://obsidian.md/"),
        new("Adobe.Acrobat.Reader.64-bit", "Adobe Acrobat Reader", AppCategory.Productivity, "View and sign PDFs", "https://www.adobe.com/acrobat/pdf-reader.html"),
        new("SumatraPDF.SumatraPDF", "SumatraPDF", AppCategory.Productivity, "Tiny, fast PDF reader", "https://www.sumatrapdfreader.org/"),

        new("VideoLAN.VLC", "VLC media player", AppCategory.Multimedia, "Plays almost any video or audio", "https://www.videolan.org/"),
        new("Spotify.Spotify", "Spotify", AppCategory.Multimedia, "Music and podcasts", "https://www.spotify.com/"),
        new("OBSProject.OBSStudio", "OBS Studio", AppCategory.Multimedia, "Recording and live streaming", "https://obsproject.com/"),
        new("Audacity.Audacity", "Audacity", AppCategory.Multimedia, "Audio recording and editing", "https://www.audacityteam.org/"),
        new("HandBrake.HandBrake", "HandBrake", AppCategory.Multimedia, "Video converter", "https://handbrake.fr/"),
        new("BlenderFoundation.Blender", "Blender", AppCategory.Multimedia, "3D creation suite", "https://www.blender.org/"),
        new("KDE.Krita", "Krita", AppCategory.Multimedia, "Digital painting", "https://krita.org/"),

        new("Discord.Discord", "Discord", AppCategory.Communication, "Voice, video and text chat", "https://discord.com/"),
        new("Zoom.Zoom", "Zoom", AppCategory.Communication, "Video meetings", "https://www.zoom.com/"),
        new("SlackTechnologies.Slack", "Slack", AppCategory.Communication, "Team messaging", "https://slack.com/"),
        new("Telegram.TelegramDesktop", "Telegram", AppCategory.Communication, "Cloud-based messaging", "https://desktop.telegram.org/"),
        new("OpenWhisperSystems.Signal", "Signal", AppCategory.Communication, "End-to-end encrypted messaging", "https://signal.org/"),

        new("Bitwarden.Bitwarden", "Bitwarden", AppCategory.Security, "Open-source password manager", "https://bitwarden.com/"),
        new("KeePassXCTeam.KeePassXC", "KeePassXC", AppCategory.Security, "Offline password manager", "https://keepassxc.org/"),
        new("Malwarebytes.Malwarebytes", "Malwarebytes", AppCategory.Security, "On-demand malware scanner", "https://www.malwarebytes.com/"),

        new("7zip.7zip", "7-Zip", AppCategory.Utilities, "File archiver", "https://www.7-zip.org/"),
        new("Microsoft.PowerToys", "PowerToys", AppCategory.Utilities, "Power-user tools from Microsoft", null),
        new("voidtools.Everything", "Everything", AppCategory.Utilities, "Instant file search", "https://www.voidtools.com/"),
        new("ShareX.ShareX", "ShareX", AppCategory.Utilities, "Screenshots and screen recording", "https://getsharex.com/"),
        new("WinDirStat.WinDirStat", "WinDirStat", AppCategory.Utilities, "See what uses your disk space", "https://windirstat.net/"),

        new("CPUID.CPU-Z", "CPU-Z", AppCategory.HardwareTools, "Processor, memory and board details", "https://www.cpuid.com/"),
        new("TechPowerUp.GPU-Z", "GPU-Z", AppCategory.HardwareTools, "Graphics card details", "https://www.techpowerup.com/"),
        new("REALiX.HWiNFO", "HWiNFO", AppCategory.HardwareTools, "Hardware details and sensors", "https://www.hwinfo.com/"),
        new("CrystalDewWorld.CrystalDiskInfo", "CrystalDiskInfo", AppCategory.HardwareTools, "Drive health (SMART)", "https://crystalmark.info/"),
        new("CrystalDewWorld.CrystalDiskMark", "CrystalDiskMark", AppCategory.HardwareTools, "Drive speed benchmark", "https://crystalmark.info/"),
    ];

    public static string DisplayName(AppCategory category) => category switch
    {
        AppCategory.HardwareTools => "Hardware tools",
        _ => category.ToString(),
    };
}
