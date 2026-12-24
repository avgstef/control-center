using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>Game Boost options. Every change is saved straight away; nothing happens until a game starts.</summary>
public sealed class GameBoostViewModel : ObservableObject
{
    public static IReadOnlyList<string> SuggestedApps { get; } = ["Discord", "Spotify", "chrome", "msedge", "firefox", "OneDrive", "ms-teams", "Slack", "Dropbox", "WhatsApp"];

    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _config;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IElevationService _elevation;
    private string _newApp = string.Empty;
    private string? _message;

    public GameBoostViewModel(GameBoostService boost, GamingConfigStore config, ISystemInfoProvider systemInfo, IElevationService elevation)
    {
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));

        PowerPlans =
        [
            new(BoostPowerPlan.HighPerformance, "High performance", "Windows' High performance plan while the game runs."),
            new(BoostPowerPlan.UltimatePerformance, "Ultimate Performance", "Windows' hidden top plan (avgstef makes a copy). Most power use."),
            new(BoostPowerPlan.KeepCurrent, "Keep my plan", "Leave the power plan alone."),
        ];
        AddAppCommand = new RelayCommand<string?>(AddApp);
        RemoveAppCommand = new RelayCommand<string?>(RemoveApp);
        RestartAsAdminCommand = new RelayCommand(() => Message = _elevation.RestartElevated().Message);
        _boost.StateChanged += (_, _) => RefreshStatus();
        Load();
    }

    public IReadOnlyList<Choice<BoostPowerPlan>> PowerPlans { get; }

    public IReadOnlyList<string> Suggestions => SuggestedApps;

    public ObservableCollection<string> AppsToClose { get; } = [];

    public IRelayCommand<string?> AddAppCommand { get; }

    public IRelayCommand<string?> RemoveAppCommand { get; }

    public IRelayCommand RestartAsAdminCommand { get; }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool IsElevated => _systemInfo.IsProcessElevated();

    public bool BoostEnabled { get => _config.Current.BoostEnabled; set => Change(c => c.BoostEnabled = value); }

    public bool BoostAllGames { get => _config.Current.BoostAllGames; set => Change(c => c.BoostAllGames = value); }

    public bool BoostSelectedGames { get => !_config.Current.BoostAllGames; set => Change(c => c.BoostAllGames = !value); }

    public Choice<BoostPowerPlan> PowerPlan
    {
        get => PowerPlans.First(p => p.Value == _config.Current.PowerPlan);
        set
        {
            if (value is not null)
            {
                Change(c => c.PowerPlan = value.Value);
            }
        }
    }

    public bool PauseWindowsUpdate { get => _config.Current.PauseWindowsUpdate; set => Change(c => c.PauseWindowsUpdate = value); }

    public bool PauseAvgstefBackgroundWork { get => _config.Current.PauseAvgstefBackgroundWork; set => Change(c => c.PauseAvgstefBackgroundWork = value); }

    public bool RecordFrames { get => _config.Current.RecordFrames; set => Change(c => c.RecordFrames = value); }

    public bool RecordSessions { get => _config.Current.RecordSessions; set => Change(c => c.RecordSessions = value); }

    public string NewApp { get => _newApp; set => SetProperty(ref _newApp, value ?? string.Empty); }

    public bool ShowAdminNote => PauseWindowsUpdate && !IsElevated;

    // ------------------------------------------------------------------ Live status

    public bool IsGameRunning => _boost.IsGameRunning;

    public string StatusTitle => _boost.ActiveGame is { } game
        ? $"{game.Name} is running"
        : BoostEnabled ? "Game Boost is ready" : "Game Boost is off";

    public string StatusDetail => _boost.ActiveGame is not null
        ? (_boost.BoostSummary ?? (BoostEnabled ? "This game is not in your Boost list." : "Turn on Game Boost to boost your next game.")) + RunningFor()
        : BoostEnabled
            ? "avgstef watches for games from your library and boosts them when they start. Everything goes back when the game closes."
            : "Turn it on to switch power plan, close distracting apps and pause updates while you play.";

    private string RunningFor()
        => _boost.ActiveSince is { } since ? $" · playing for {GameBoostService.FormatDuration(DateTimeOffset.Now - since)}" : string.Empty;

    private void Load()
    {
        AppsToClose.Clear();
        foreach (var app in _config.Current.AppsToClose)
        {
            AppsToClose.Add(app);
        }
    }

    private void AddApp(string? name)
    {
        var clean = GamingRules.CleanProcessName(name ?? _newApp);
        if (clean is null)
        {
            Message = "Type the app's program name, for example Discord or chrome.";
            return;
        }

        if (GamingRules.IsProtectedProcess(clean))
        {
            Message = $"{clean} is part of Windows, a game launcher or anti-cheat, so Game Boost never closes it.";
            return;
        }

        var config = _config.Current;
        if (config.AppsToClose.Contains(clean, StringComparer.OrdinalIgnoreCase))
        {
            NewApp = string.Empty;
            return;
        }

        if (config.AppsToClose.Count >= GamingConfig.MaxAppsToClose)
        {
            Message = $"The list holds up to {GamingConfig.MaxAppsToClose.ToString(CultureInfo.CurrentCulture)} apps.";
            return;
        }

        config.AppsToClose.Add(clean);
        _config.Save(config);
        NewApp = string.Empty;
        Message = null;
        Load();
    }

    private void RemoveApp(string? name)
    {
        if (name is null)
        {
            return;
        }

        var config = _config.Current;
        config.AppsToClose.RemoveAll(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        _config.Save(config);
        Load();
    }

    private void Change(Action<GamingConfig> change)
    {
        var config = _config.Current;
        change(config);
        _config.Save(config);
        OnPropertyChanged(string.Empty);
    }

    internal void RefreshStatus()
    {
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
    }
}

/// <summary>One finished session in the Sessions list.</summary>
public sealed class GameSessionItemViewModel(GameSessionReport report)
{
    public GameSessionReport Report { get; } = report;

    public string GameName => Report.GameName;

    public string WhenText => Report.Started.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public string DurationText => GameBoostService.FormatDuration(Report.Duration);

    public string CpuText => Pair(Report.CpuAverage, Report.CpuPeak, "%");

    public string GpuText => Pair(Report.GpuAverage, Report.GpuPeak, "%");

    public string MemoryText => Pair(Report.MemoryAverage, Report.MemoryPeak, "%");

    public string TemperatureText => Pair(Report.GpuTemperatureAverage, Report.GpuTemperaturePeak, " °C");

    public bool HasTemperature => Report.GpuTemperatureAverage is not null;

    public double CpuBar => (Report.CpuAverage ?? 0) / 100.0;

    public double GpuBar => (Report.GpuAverage ?? 0) / 100.0;

    public double MemoryBar => (Report.MemoryAverage ?? 0) / 100.0;

    public bool HasFrames => Report.FpsAverage is not null;

    public string FpsText => Report.FpsAverage is { } fps ? fps.ToString("0", CultureInfo.CurrentCulture) : "–";

    public string LowText => Report.FpsLow1 is { } low ? low.ToString("0", CultureInfo.CurrentCulture) : "–";

    public string StutterText => Report.StuttersPerMinute switch
    {
        null => "–",
        < 0.1 => "none",
        < 1 => $"about 1 in {Math.Round(1 / Report.StuttersPerMinute.Value).ToString("0", CultureInfo.CurrentCulture)} min",
        var many => $"{many.Value.ToString("0.#", CultureInfo.CurrentCulture)} per min",
    };

    public string? FpsNote => HasFrames ? null : Report.FpsNote;

    public string? Comparison => Report.Comparison;

    /// <summary>What the session ran with, for example "Quiet · driver 591.44 · 2560 × 1440 at 144 Hz".</summary>
    public string SetupText => string.Join(" · ", new[]
    {
        Report.Profile is { } profile ? $"{profile} profile" : null, Report.DriverVersion is { } driver ? $"driver {driver}" : null, Report.Screen,
    }.OfType<string>());

    public bool HasSetup => SetupText.Length > 0;

    public string BoostText => Report.Boosted ? "Boosted" : "Not boosted";

    public IReadOnlyList<string> Findings => Report.Findings;

    private static string Pair(double? average, double? peak, string unit)
        => average is null ? "Not reported" : string.Create(CultureInfo.CurrentCulture, $"avg {average:0}{unit} · peak {peak:0}{unit}");
}

/// <summary>Reports of recent game sessions, newest first.</summary>
public sealed class GameSessionsViewModel : ObservableObject
{
    private readonly GameSessionStore _store;
    private readonly IConfirmationService _confirm;
    private readonly IUiDispatcher _dispatcher;

    public GameSessionsViewModel(GameSessionStore store, IConfirmationService confirm, IUiDispatcher dispatcher)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        ClearCommand = new AsyncRelayCommand(ClearAsync, () => Sessions.Count > 0);
        _store.Added += (_, _) => _dispatcher.Post(Load);
    }

    public ObservableCollection<GameSessionItemViewModel> Sessions { get; } = [];

    public bool IsEmpty => Sessions.Count == 0;

    public IAsyncRelayCommand ClearCommand { get; }

    public GameSessionItemViewModel? Latest => Sessions.FirstOrDefault();

    public void Load()
    {
        Sessions.Clear();
        foreach (var report in _store.All)
        {
            Sessions.Add(new GameSessionItemViewModel(report));
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Latest));
        ClearCommand.NotifyCanExecuteChanged();
    }

    private async Task ClearAsync()
    {
        if (await _confirm.ConfirmAsync("Clear session reports?", "All saved game session reports are deleted. This cannot be undone.", "Clear", isDestructive: true))
        {
            _store.Clear();
            Load();
        }
    }
}
