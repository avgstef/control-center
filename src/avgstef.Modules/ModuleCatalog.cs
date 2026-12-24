using avgstef.Core.Modules;

namespace avgstef.Modules;

/// <summary>
/// The single source of truth for avgstef's modules, their roadmap phase and whether they are usable yet.
/// Navigation, the sidebar and global search are all driven from this catalog.
/// </summary>
public sealed class ModuleCatalog : IModuleCatalog
{
    private readonly IReadOnlyList<ModuleDescriptor> _modules;
    private readonly Dictionary<string, ModuleDescriptor> _byId;

    public ModuleCatalog()
        : this(CreateDefaultModules())
    {
    }

    public ModuleCatalog(IEnumerable<ModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        _modules = modules.ToList();
        _byId = new Dictionary<string, ModuleDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in _modules)
        {
            if (!_byId.TryAdd(module.Id, module))
            {
                throw new ArgumentException($"Duplicate module id '{module.Id}'.", nameof(modules));
            }
        }
    }

    public IReadOnlyList<ModuleDescriptor> Modules => _modules;

    public ModuleDescriptor? Find(string id)
    {
        if (id is null)
        {
            return null;
        }

        if (_byId.TryGetValue(id, out var module))
        {
            return module;
        }

        // Parts of a page can be opened directly; the page then shows that part.
        var page = id.ToLowerInvariant() switch
        {
            ModuleIds.Updates => ModuleIds.Software,
            ModuleIds.Cleanup or ModuleIds.Startup => ModuleIds.Maintenance,
            _ => null,
        };
        return page is not null && _byId.TryGetValue(page, out var owner) ? owner : null;
    }

    public IReadOnlyList<ModuleDescriptor> Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var term = query.Trim();
        return _modules
            .Where(m => m.Matches(term))
            .OrderByDescending(m => m.Title.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(m => m.IsAvailable)
            .ToList();
    }

    public static IReadOnlyList<ModuleDescriptor> CreateDefaultModules() =>
    [
        new(ModuleIds.Home, "Home",
            "Your last game, what your PC is doing, and the switches you use most.",
            "Icon.Home", 1, ModuleAvailability.Available,
            ["home", "start", "hub", "play", "refresh rate", "power mode", "keep awake", "running apps"],
            []),

        new(ModuleIds.Games, "Games",
            "Your library with footage, settings per game and past sessions.",
            "Icon.Gamepad", 1, ModuleAvailability.Available,
            ["library", "launcher", "steam", "epic", "play", "session", "clip", "trailer"],
            []),

        new(ModuleIds.Performance, "Performance",
            "Fan curves, power limit, overclocking and processor settings, as profiles.",
            "Icon.Cpu", 10, ModuleAvailability.Available,
            ["fan", "fans", "fan control", "curve", "overclock", "clock", "power limit", "undervolt", "temperature", "turbo", "profile", "gpu", "cpu", "noise"],
            []),

        new(ModuleIds.FrameTest, "FPS test",
            "Measure a game before and after a change and see what it really did.",
            "Icon.Pulse", 10, ModuleAvailability.Available,
            ["fps", "benchmark", "frame rate", "frames", "stutter", "1% low", "compare", "before", "after"],
            []),

        new(ModuleIds.Network, "Network",
            "The fastest DNS, the delay to game servers, and which app uses your connection.",
            "Icon.Network", 10, ModuleAvailability.Available,
            ["game servers", "region", "dns", "ping", "latency", "internet", "bandwidth", "download", "traffic", "cloudflare"],
            []),

        new(ModuleIds.Overlay, "Overlay",
            "Live numbers, your own crosshair and shortcuts on top of your game.",
            "Icon.Overlay", 10, ModuleAvailability.Available,
            ["hud", "in-game", "osd", "stats", "fps", "crosshair", "shortcut", "hotkey", "keys"],
            []),

        new(ModuleIds.Widgets, "Widgets",
            "Small live panels on your desktop: this PC, your last game, playtime, Game Boost, ping and storage.",
            "Icon.Dashboard", 10, ModuleAvailability.Available,
            ["desktop", "gadget", "panel", "playtime", "ping", "storage"],
            []),

        new(ModuleIds.BlindTest, "Blind test",
            "Find out whether you can really tell two refresh rates apart while you play.",
            "Icon.Blind", 10, ModuleAvailability.Available,
            ["refresh rate", "hz", "144", "240", "placebo", "compare", "abx"],
            []),

        new(ModuleIds.Tune, "Tune",
            "Choose how hard your PC should work, and review every change first.",
            "Icon.Bolt", 10, ModuleAvailability.Available,
            ["preset", "performance", "gaming", "power saver", "extreme", "tweaks"],
            []),

        new(ModuleIds.Care, "Care",
            "One check for space, updates, drivers and startup.",
            "Icon.Restore", 10, ModuleAvailability.Available,
            ["check", "scan", "clean", "updates", "drivers", "startup", "health"],
            []),

        new(ModuleIds.Match, "Match check",
            "A quick look before a match, and a clean match for games with a strict anti-cheat.",
            "Icon.Check", 10, ModuleAvailability.Available,
            ["ready", "before a match", "ranked", "anti-cheat", "anticheat", "vanguard", "ban", "clean match", "microphone", "muted", "download", "packet loss"],
            []),

        new(ModuleIds.TweakCheck, "Check a tweak",
            "Paste a script or a registry file from the internet and read what each line does. Nothing is run.",
            "Icon.Search", 10, ModuleAvailability.Available,
            ["reddit", "youtube", "script", "registry file", ".reg", "batch", "powershell", "placebo", "explain", "safe", "translator"],
            []),

        new(ModuleIds.Changes, "Changes",
            "Everything avgstef changed on this PC, and the way back for each of it.",
            "Icon.Clock", 10, ModuleAvailability.Available,
            ["undo", "history", "put back", "revert", "rollback", "reset", "what changed", "trial"],
            []),

        new(ModuleIds.Crashes, "Crashes",
            "Blue screens, sudden restarts and game crashes that Windows recorded, in plain words.",
            "Icon.Warning", 10, ModuleAvailability.Available,
            ["blue screen", "bsod", "crash", "freeze", "restart", "error", "event log", "whea", "hang", "why did my game close"],
            []),

        new(ModuleIds.Dashboard, "This PC",
            "Live overview of this PC: Windows, processor, memory, storage, network and battery.",
            "Icon.Dashboard", 1, ModuleAvailability.Available,
            ["dashboard", "overview", "status", "cpu", "memory", "ram", "storage", "uptime", "battery", "network"],
            []),

        new(ModuleIds.Software, "Apps",
            "Discover, install and remove apps with WinGet; app updates with pinning, Windows and driver updates, queue and history.",
            "Icon.Package", 3, ModuleAvailability.Available,
            ["apps", "install", "uninstall", "update", "upgrade", "winget", "programs", "software", "software manager",
             "update center", "windows update", "patch", "schedule", "pinning", "history"],
            []),

        new(ModuleIds.Gaming, "Game tools",
            "Your game library, per-game settings, Game Boost, display and network checks, controller tester and session reports.",
            "Icon.Gamepad", 9, ModuleAvailability.Available,
            ["games", "steam", "epic", "xbox", "game pass", "fps", "boost", "refresh rate", "hz", "ping", "latency",
             "controller", "gamepad", "polling rate", "shader cache", "gpu preference", "game mode"],
            []),

        new(ModuleIds.Optimization, "All tweaks",
            "Safe, Balanced and Aggressive tweaks, each with risk, benefit and rollback details.",
            "Icon.Bolt", 4, ModuleAvailability.Available,
            ["optimization", "tweaks", "performance", "speed", "privacy", "visual effects", "context menu", "file extensions"],
            []),

        new(ModuleIds.Debloat, "Preinstalled apps",
            "Review and remove unwanted preinstalled apps with dependency checks.",
            "Icon.Trash", 4, ModuleAvailability.Available,
            ["debloat", "debloating", "bloatware", "remove apps", "appx", "preinstalled", "store apps"],
            []),

        new(ModuleIds.Drivers, "Drivers",
            "Every driver with version, date and hardware IDs, devices with problems, driver updates and backups.",
            "Icon.Plug", 7, ModuleAvailability.Available,
            ["devices", "hardware", "driver backup", "driver update", "device manager", "hardware id", "firmware", "bios"],
            []),

        new(ModuleIds.Personalization, "Windows look",
            "Windows theme, taskbar, Start, File Explorer, desktop icons, wallpaper and profiles you can export.",
            "Icon.Brush", 6, ModuleAvailability.Available,
            ["personalization", "theme", "dark mode", "light mode", "wallpaper", "taskbar", "start menu", "explorer", "desktop icons", "profile", "appearance"],
            []),

        new(ModuleIds.Recovery, "Backups",
            "Restore points, registry and driver backups, configuration snapshots.",
            "Icon.Restore", 5, ModuleAvailability.Available,
            ["recovery", "undo", "backup", "restore point", "system restore", "rollback", "snapshot", "registry", "drivers"],
            []),

        new(ModuleIds.Monitoring, "Live readings",
            "Processor, graphics, memory and disks with live CPU, memory and GPU graphs, drive health counters and alerts.",
            "Icon.Pulse", 2, ModuleAvailability.Available,
            ["hardware monitor", "sensors", "hardware", "gpu", "graphics", "ram", "memory modules", "disk", "ssd", "nvme", "bios", "temperature"],
            []),

        new(ModuleIds.Maintenance, "Clean up",
            "Preview-first cleanup, Recycle Bin, startup apps, large files and storage overview.",
            "Icon.Sparkle", 8, ModuleAvailability.Available,
            ["maintenance", "clean", "cleanup", "temp files", "cache", "recycle bin", "startup", "large files", "storage", "disk space"],
            []),

        new(ModuleIds.Settings, "Settings",
            "Appearance, monitoring, notifications, logging and storage locations.",
            "Icon.Sliders", 1, ModuleAvailability.Available,
            ["preferences", "options", "accent", "theme", "animations", "logs", "about"],
            []),
    ];
}
