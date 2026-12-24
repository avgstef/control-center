using avgstef.App.ViewModels;
using avgstef.Core.Modules;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using avgstef.Modules.Optimization;

namespace avgstef.App.Services;

public enum FoundKind
{
    Page,
    Action,
    Tweak,
    Game,
    Setting,
}

/// <summary>One thing the search field found.</summary>
/// <param name="Id">The module that opens, when it is a page.</param>
/// <param name="Detail">Where it is, or what it does.</param>
public sealed record FoundItem(FoundKind Kind, string Id, string Title, string Detail, string IconKey, Action Open)
{
    public string KindText => Kind switch
    {
        FoundKind.Page => "Page",
        FoundKind.Action => "Do it",
        FoundKind.Tweak => "Tweak",
        FoundKind.Game => "Game",
        _ => "Setting",
    };
}

/// <summary>
/// One search over pages, tweaks, games, settings and simple actions. Whatever changes Windows only opens the page where it is
/// reviewed; the actions here are the harmless ones that also have a shortcut.
/// </summary>
public sealed class FindAnything
{
    private const int Most = 12;
    private const int MostOfAKind = 6;

    /// <summary>What is on the Settings page, with the words people use for it.</summary>
    private static readonly (string Title, string Words)[] Settings =
    [
        ("Accent colour", "color orange theme"), ("Look", "black dark graphite midnight surface background"), ("Interface size", "scale zoom bigger smaller text"),
        ("Font", "typeface segoe san francisco"), ("Corners", "round sharp"), ("Animations", "motion speed effects"), ("Transparency", "glass wallpaper sidebar"),
        ("Smooth scrolling", "wheel"), ("Your name", "greeting"), ("Start with Windows", "autostart sign-in login minimized"), ("Alerts", "warning processor memory disk temperature heat"),
        ("Update checks", "apps winget new version"), ("What leaves this PC", "privacy internet connections pictures icons"), ("Restore point before changes", "backup safety"),
        ("Logging", "log level report problem diagnostics"), ("About avgstef", "version licence"),
    ];

    private static readonly Dictionary<string, string> PartWords = new(StringComparer.Ordinal)
    {
        [ModuleSections.Sessions] = "history playtime reports last played",
        [ModuleSections.Boost] = "boost close apps power plan while a game runs",
        [ModuleSections.GameTweaks] = "game mode gpu scheduling fullscreen mouse acceleration",
        [ModuleSections.GameCaches] = "shader cache launcher leftovers logs clean",
        [ModuleSections.Display] = "refresh rate hz hdr monitor stuck at 60",
        [ModuleSections.Controller] = "gamepad polling rate mouse input stick drift",
        [ModuleSections.Ping] = "ping latency region delay test",
        [ModuleSections.Graphics] = "gpu overclock clock power limit undervolt nvidia fan",
        [ModuleSections.Processor] = "cpu turbo boost power plan",
        [ModuleSections.Fans] = "fan curve noise motherboard cooling pump",
        [ModuleSections.Numbers] = "hud osd fps in-game stats",
        [ModuleSections.Crosshair] = "aim reticle dot",
        [ModuleSections.Shortcuts] = "hotkey keys keyboard",
    };

    /// <summary>Parts of a page that people look for by name.</summary>
    private static readonly (string Target, string Title, string Path, string Icon, string Words)[] Parts =
    [
        (ModuleIds.Updates, "App updates", "Care › Apps › Updates", "Icon.Download", "winget upgrade new version windows update"),
        (ModuleIds.Startup, "Startup apps", "Care › Clean up › Startup apps", "Icon.Rocket", "autostart sign-in boot"),
        (ModuleIds.Maintenance + ":large", "Large files", "Care › Clean up › Large files", "Icon.Folder", "big space disk full"),
        (ModuleIds.Maintenance + ":storage", "Storage", "Care › Clean up › Storage", "Icon.Storage", "disk space drive ssd free"),
    ];

    private readonly IModuleCatalog _catalog;
    private readonly INavigationService _navigation;
    private readonly Func<IEnumerable<FoundItem>> _more;

    /// <param name="more">Games and actions, which exist only while the app runs. Null in tests.</param>
    public FindAnything(IModuleCatalog catalog, INavigationService navigation, Func<IEnumerable<FoundItem>>? more = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _more = more ?? (() => []);
    }

    /// <summary>Raised before the tweak list opens, with the tweak to show there.</summary>
    public event EventHandler<TweakDefinition>? TweakChosen;

    public IReadOnlyList<FoundItem> Search(string? query)
    {
        var words = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var whole = string.Join(' ', words);
        var found = new List<(FoundItem Item, int Rank)>();
        void Add(FoundItem item, params string[] alsoIn)
        {
            if (Rank(whole, words, item.Title, alsoIn) is { } rank)
            {
                found.Add((item, rank));
            }
        }

        foreach (var (area, tab) in ModuleSections.Areas.SelectMany(a => a.Tabs, (a, t) => (a, t)))
        {
            if (_catalog.Find(tab.ModuleId) is not { } module)
            {
                continue;
            }

            // A part of a module has words of its own; the words of the module would lead to all of its parts.
            string[] also = tab.Section is null ? [module.Title, module.Summary, .. module.Keywords] : PartWords.TryGetValue(tab.Target, out var own) ? [own] : [];
            var title = area.Tabs.Count > 1 && tab == area.Tabs[0] ? $"{area.Title}: {tab.Title}" : tab.Title;
            Add(new FoundItem(FoundKind.Page, tab.Target, title, ModuleSections.PathOf(tab.Target) ?? module.Summary, module.IconKey, () => _navigation.NavigateTo(tab.Target)), [area.Title, .. also]);
        }

        foreach (var (target, title, path, icon, also) in Parts)
        {
            Add(new FoundItem(FoundKind.Page, target, title, path, icon, () => _navigation.NavigateTo(target)), also);
        }

        if (_catalog.Find(ModuleIds.Settings) is { } settings)
        {
            Add(new FoundItem(FoundKind.Page, settings.Id, settings.Title, settings.Summary, settings.IconKey, () => _navigation.NavigateTo(settings.Id)), [.. settings.Keywords]);
        }

        foreach (var item in _more())
        {
            Add(item, item.Detail);
        }

        foreach (var tweak in TweakCatalog.Offered)
        {
            Add(new FoundItem(FoundKind.Tweak, tweak.Id, tweak.Name, $"Tune › All tweaks › {tweak.Category}", "Icon.Bolt", () => OpenTweak(tweak)), tweak.Category, tweak.Description);
        }

        foreach (var (title, also) in Settings)
        {
            Add(new FoundItem(FoundKind.Setting, ModuleIds.Settings, title, "Settings", "Icon.Settings", () => _navigation.NavigateTo(ModuleIds.Settings)), also);
        }

        return found
            .OrderBy(f => f.Rank).ThenBy(f => f.Item.Kind).ThenBy(f => f.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .GroupBy(f => f.Item.Kind).SelectMany(g => g.Take(MostOfAKind))
            .OrderBy(f => f.Rank).ThenBy(f => f.Item.Kind)
            .Select(f => f.Item).Take(Most).ToList();
    }

    private void OpenTweak(TweakDefinition tweak)
    {
        TweakChosen?.Invoke(this, tweak);
        _navigation.NavigateTo(ModuleIds.Optimization);
    }

    /// <summary>0 is best: the title is or starts with the search, then a word in it, then somewhere in it, then the other texts. Null when a word is missing.</summary>
    internal static int? Rank(string whole, string[] words, string title, IReadOnlyList<string> also)
    {
        const StringComparison any = StringComparison.CurrentCultureIgnoreCase;
        if (string.Equals(title, whole, any))
        {
            return 0;
        }

        if (title.StartsWith(whole, any))
        {
            return 1;
        }

        if (words.All(w => title.Contains(w, any)))
        {
            return title.Split(' ', '-', '(').Any(t => t.StartsWith(words[0], any)) ? 2 : 3;
        }

        return words.All(w => title.Contains(w, any) || also.Any(a => a.Contains(w, any)))
            ? also.Any(a => string.Equals(a, whole, any)) ? 3 : 4
            : null;
    }

    /// <summary>The games in the library and what can be done at once.</summary>
    public static IEnumerable<FoundItem> FromApp(GamesViewModel games, PerformanceService performance, PerformanceConfigStore profiles, GamingConfigStore gaming, HudConfigStore hud, IPowerModeSwitcher power, INavigationService navigation)
    {
        foreach (var game in games.Library.AllGames)
        {
            yield return new FoundItem(FoundKind.Game, game.Id, game.Name, $"Games › Library › {game.LauncherName}", "Icon.Gamepad", () =>
            {
                navigation.NavigateTo(ModuleIds.Games);
                games.Library.SelectedGame = game;
            });
        }

        foreach (var profile in profiles.Current.Profiles.Where(p => p.Id != performance.Profile.Id))
        {
            yield return new FoundItem(FoundKind.Action, "profile", $"{profile.Name} profile", "Use this performance profile now", "Icon.Cpu", () => performance.Choose(profile.Id));
        }

        var boost = gaming.Current.BoostEnabled;
        yield return new FoundItem(FoundKind.Action, "boost", $"Turn Game Boost {(boost ? "off" : "on")}", "Closes chosen apps while a game runs", "Icon.Rocket", () =>
        {
            var config = gaming.Current;
            config.BoostEnabled = !boost;
            gaming.Save(config);
        });

        var overlay = hud.Current.Overlay.Enabled;
        yield return new FoundItem(FoundKind.Action, "overlay", $"Turn the overlay {(overlay ? "off" : "on")}", "Live numbers on top of your game", "Icon.Overlay", () => hud.Update(c => c.Overlay.Enabled = !overlay));

        if (power.Read() is { } mode)
        {
            foreach (var other in Enum.GetValues<PowerMode>().Where(m => m != mode))
            {
                yield return new FoundItem(FoundKind.Action, "power", $"Windows power mode: {PowerName(other)}", $"Now: {PowerName(mode)}", "Icon.Battery", () => power.Set(other));
            }
        }
    }

    private static string PowerName(PowerMode mode) => mode switch
    {
        PowerMode.Efficiency => "saves energy",
        PowerMode.Performance => "best performance",
        _ => "balanced",
    };
}
