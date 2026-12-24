using avgstef.Modules.Changes;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Formatting;
using avgstef.Core.Gaming;
using avgstef.Core.Maintenance;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Modules.Gaming;
using avgstef.Modules.Maintenance;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public enum GamingTab
{
    Library,
    Boost,
    Display,
    Network,
    Input,
    Tweaks,
    Cleanup,
    Sessions,
}

/// <summary>Cleanup for gamers (shader and launcher caches) and launchers that start with Windows.</summary>
public sealed class GameCleanupViewModel : ObservableObject
{
    private readonly GameBoostService _boost;
    private readonly IProcessInspector _processes;
    private readonly ISafeDelete _delete;
    private readonly IStartupManager _startup;
    private readonly IConfirmationService _confirm;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly IElevationService _elevation;
    private readonly TimeProvider _time;
    private readonly ILogger<CleanupService> _cleanupLogger;
    private CleanupService? _cleanup;
    private bool _isBusy;
    private bool _hasScanned;
    private string? _message;
    private string? _progress;

    private readonly ChangeLedger? _ledger;

    public GameCleanupViewModel(
        GameBoostService boost,
        IProcessInspector processes,
        ISafeDelete delete,
        IStartupManager startup,
        IConfirmationService confirm,
        IActivityLog activity,
        INotificationService notifications,
        IElevationService elevation,
        TimeProvider time,
        ILogger<CleanupService> cleanupLogger,
        ChangeLedger? ledger = null)
    {
        _ledger = ledger;
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _delete = delete ?? throw new ArgumentNullException(nameof(delete));
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _cleanupLogger = cleanupLogger ?? throw new ArgumentNullException(nameof(cleanupLogger));
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && _hasScanned && SelectedBytes > 0);
    }

    public ObservableCollection<CleanupCategoryViewModel> Categories { get; } = [];

    public ObservableCollection<StartupItemViewModel> Launchers { get; } = [];

    public IAsyncRelayCommand ScanCommand { get; }

    public IAsyncRelayCommand CleanCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                ScanCommand.NotifyCanExecuteChanged();
                CleanCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string? Progress { get => _progress; private set => SetProperty(ref _progress, value); }

    public long SelectedBytes => Categories.Where(c => c.IsSelected && c.IsAvailable).Sum(c => c.Bytes);

    public string SelectedText => _hasScanned ? $"{ByteFormatter.Format(SelectedBytes)} selected" : "Scan to see how much space the caches use";

    public bool HasNoLaunchers => Launchers.Count == 0;

    public void OnShown()
    {
        LoadLaunchers();
        if (!_hasScanned && !IsBusy)
        {
            _ = ScanAsync();
        }
    }

    /// <summary>Steam library folders, from the games found in the library.</summary>
    internal static IReadOnlyList<string> SteamLibraries(IEnumerable<GameInfo> games)
        => games.Where(g => g.Launcher == GameLauncher.Steam)
            .Select(g =>
            {
                var index = g.InstallPath.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase);
                return index > 0 ? g.InstallPath[..index] : null;
            })
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal async Task ScanAsync()
    {
        IsBusy = true;
        Message = null;
        try
        {
            _cleanup = new CleanupService(GameCleanupRules.ForWindows(SteamLibraries(_boost.Games)), _processes, _delete, _time, _cleanupLogger);
            var elevated = _elevation.IsElevated;
            Categories.Clear();
            foreach (var rule in _cleanup.Rules)
            {
                Categories.Add(new CleanupCategoryViewModel(rule, elevated || !rule.RequiresAdministrator, OnSelectionChanged));
            }

            var results = await _cleanup.ScanAsync(new Progress<string>(p => Progress = p));
            foreach (var category in Categories)
            {
                category.Scan = category.CanRun ? results.FirstOrDefault(r => r.Rule.Id == category.Rule.Id) : null;
            }

            _hasScanned = true;
        }
        catch (OperationCanceledException)
        {
            Message = "Scan cancelled.";
        }
        finally
        {
            Progress = null;
            IsBusy = false;
            OnSelectionChanged();
        }
    }

    internal async Task CleanAsync()
    {
        if (_cleanup is null)
        {
            return;
        }

        if (_boost.IsGameRunning)
        {
            Message = $"{_boost.ActiveGame?.Name} is running. Close the game first: it may be using these caches.";
            return;
        }

        var chosen = Categories.Where(c => c.IsSelected && c.IsAvailable).ToList();
        if (chosen.Count == 0)
        {
            return;
        }

        var text = new StringBuilder("These caches are removed and rebuilt automatically when needed:\n\n");
        foreach (var category in chosen)
        {
            text.Append("• ").Append(category.Name).Append(" — ").Append(category.SizeText).Append('\n');
        }

        text.Append("\nThe first launch of each game afterwards can stutter briefly while shaders are rebuilt. Files in use are skipped.");
        if (!await _confirm.ConfirmAsync("Clear game caches?", text.ToString(), "Clear caches", isDestructive: true))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var report = await _cleanup.CleanAsync(chosen.Select(c => c.Scan!), new Progress<string>(p => Progress = p));
            var summary = $"Freed {ByteFormatter.Format(report.FreedBytes)} ({Amount.Of(report.Deleted, "file")} removed"
                + (report.Skipped > 0 ? $", {report.Skipped.ToString("N0", CultureInfo.CurrentCulture)} in use and skipped)." : ").");
            Message = summary;
            _activity.Record(ActivitySeverity.Success, "Game caches cleared", summary);
            _notifications.Post(NotificationSeverity.Success, "Game caches cleared", summary);
        }
        catch (OperationCanceledException)
        {
            Message = "Cleanup cancelled.";
        }
        finally
        {
            Progress = null;
            IsBusy = false;
        }

        await ScanAsync();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedText));
        CleanCommand.NotifyCanExecuteChanged();
    }

    internal void LoadLaunchers()
    {
        Launchers.Clear();
        var elevated = _elevation.IsElevated;
        try
        {
            foreach (var item in _startup.List().Where(GameCleanupRules.IsLauncher))
            {
                Launchers.Add(new StartupItemViewModel(item, elevated || !item.RequiresAdministrator, ToggleLauncherAsync));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Message = "Startup apps could not be read: " + PlainError.Explain(ex);
        }

        OnPropertyChanged(nameof(HasNoLaunchers));
    }

    private async Task ToggleLauncherAsync(StartupItemViewModel item, bool enable)
    {
        if (!enable && !await _confirm.ConfirmAsync($"Stop {item.Name} starting with Windows?",
                "The launcher stays installed and opens when you start a game or open it yourself. You can turn this back on here, in Care, Task Manager or Settings.",
                "Turn off"))
        {
            item.RefreshState();
            return;
        }

        var result = _startup.SetEnabled(item.Item, enable);
        Message = result.Message;
        if (result.Succeeded)
        {
            item.IsEnabled = enable;
            item.Item = item.Item with { IsEnabled = enable };
            _ledger?.NoteStartup(item.Item, enable);
            _activity.Record(ActivitySeverity.Success, $"Launcher {item.Name} {(enable ? "starts with Windows again" : "no longer starts with Windows")}");
        }
        else
        {
            item.RefreshState();
        }
    }
}

/// <summary>Holds the Gaming page's own copy of the tweak list, limited to gaming-related categories.</summary>
public sealed class GamingTweaksViewModel
{
    public static IReadOnlyList<string> Categories { get; } = ["Gaming", "GPU & graphics", "CPU & scheduling", "Input", "Network", "Power", "Boot & timers"];

    public GamingTweaksViewModel(OptimizationViewModel tweaks)
    {
        Tweaks = tweaks ?? throw new ArgumentNullException(nameof(tweaks));
        Tweaks.UseScope(Categories);
    }

    public OptimizationViewModel Tweaks { get; }
}

/// <summary>
/// Gaming: your game library with per-game settings, Game Boost, display and network checks, an input tester,
/// gaming tweaks, cleanup for gamers and session reports.
/// </summary>
public sealed class GamingViewModel : ObservableObject, IPageLifecycle, IHasHeroStats, IPageWithSections
{
    private readonly GameBoostService _boost;
    private readonly HeroStat[] _heroStats;
    private GamingTab _selectedTab = GamingTab.Boost;
    private GamingTab? _shownTab;
    private bool _isActive;

    public GamingViewModel(
        GameBoostService boost,
        GameLibraryViewModel library,
        GameBoostViewModel boostOptions,
        DisplayCheckViewModel display,
        NetworkTestViewModel network,
        InputTestViewModel input,
        GamingTweaksViewModel tweaks,
        GameCleanupViewModel cleanup,
        GameSessionsViewModel sessions)
    {
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        Library = library ?? throw new ArgumentNullException(nameof(library));
        Boost = boostOptions ?? throw new ArgumentNullException(nameof(boostOptions));
        Display = display ?? throw new ArgumentNullException(nameof(display));
        Network = network ?? throw new ArgumentNullException(nameof(network));
        Input = input ?? throw new ArgumentNullException(nameof(input));
        Tweaks = (tweaks ?? throw new ArgumentNullException(nameof(tweaks))).Tweaks;
        Cleanup = cleanup ?? throw new ArgumentNullException(nameof(cleanup));
        Sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _heroStats =
        [
            new("Games", "—", "Icon.Gamepad"),
            new("Game Boost", "—", "Icon.Rocket"),
            new("Playing", "—", "Icon.Play"),
            new("Sessions", "—", "Icon.Clock"),
        ];
        SelectTabCommand = new RelayCommand<string?>(t => { if (Enum.TryParse<GamingTab>(t, out var tab)) { SelectedTab = tab; } });
        _boost.StateChanged += (_, _) => RefreshHero();
        RefreshHero();
    }

    public GameLibraryViewModel Library { get; }

    public GameBoostViewModel Boost { get; }

    public DisplayCheckViewModel Display { get; }

    public NetworkTestViewModel Network { get; }

    public InputTestViewModel Input { get; }

    public OptimizationViewModel Tweaks { get; }

    public GameCleanupViewModel Cleanup { get; }

    public GameSessionsViewModel Sessions { get; }

    /// <summary>The facts about games are only of use next to the sessions and Game Boost.</summary>
    public IReadOnlyList<HeroStat> HeroStats => _selectedTab is GamingTab.Sessions or GamingTab.Boost ? _heroStats : [];

    public IRelayCommand<string?> SelectTabCommand { get; }

    public GamingTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value) && _isActive)
            {
                ShowTab(value);
            }
        }
    }

    public string? CurrentSection => _selectedTab.ToString();

    public void ShowSection(string sectionId)
    {
        if (Enum.TryParse<GamingTab>(sectionId, ignoreCase: true, out var tab))
        {
            SelectedTab = tab;
        }
    }

    public void OnNavigatedTo()
    {
        _isActive = true;
        Sessions.Load();
        ShowTab(_selectedTab);
        RefreshHero();
    }

    public void OnNavigatedFrom()
    {
        _isActive = false;
        HideTab();
    }

    private void ShowTab(GamingTab tab)
    {
        HideTab();
        _shownTab = tab;
        switch (tab)
        {
            case GamingTab.Library:
                Library.OnShown();
                break;
            case GamingTab.Display:
                Display.OnShown();
                break;
            case GamingTab.Input:
                Input.OnShown();
                break;
            case GamingTab.Tweaks:
                Tweaks.OnNavigatedTo();
                break;
            case GamingTab.Cleanup:
                Cleanup.OnShown();
                break;
            case GamingTab.Sessions:
                Sessions.Load();
                break;
            case GamingTab.Boost:
                Boost.RefreshStatus();
                break;
        }
    }

    private void HideTab()
    {
        switch (_shownTab)
        {
            case GamingTab.Library:
                Library.OnHidden();
                break;
            case GamingTab.Display:
                Display.OnHidden();
                break;
            case GamingTab.Input:
                Input.OnHidden();
                break;
            case GamingTab.Tweaks:
                Tweaks.OnNavigatedFrom();
                break;
        }

        _shownTab = null;
    }

    private void RefreshHero()
    {
        _heroStats[0].Value = HeroStat.Show(_boost.HasScanned ? _boost.Games.Count.ToString(CultureInfo.CurrentCulture) : "…");
        _heroStats[1].Value = HeroStat.Show(Boost.BoostEnabled ? "On" : "Off");
        _heroStats[2].Value = HeroStat.Show(_boost.ActiveGame?.Name ?? "Nothing");
        _heroStats[3].Value = HeroStat.Show(Sessions.Sessions.Count.ToString(CultureInfo.CurrentCulture));
    }
}
