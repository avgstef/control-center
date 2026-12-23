using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Formatting;
using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>A recently played game on the Home page.</summary>
public sealed class HomeGame(GameItemViewModel item, string note) : ObservableObject
{
    private bool _isSelected;
    private string _note = note;

    public GameItemViewModel Item { get; } = item;

    public string Name => Item.Name;

    public string Note { get => _note; set => SetProperty(ref _note, value); }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>The last place in the row of games, which adds one.</summary>
public sealed class AddGameTile;

/// <summary>A figure about the chosen game.</summary>
public sealed record GameFact(string Name, string Value);

/// <summary>Something avgstef noticed that takes one click to deal with.</summary>
public sealed class WorthFixing(string text, string action, Action run) : ObservableObject
{
    private string _text = text;

    public string Text { get => _text; set => SetProperty(ref _text, value); }

    public string Action { get; } = action;

    public IRelayCommand Command { get; } = new RelayCommand(run);
}

/// <summary>One live reading with its graph.</summary>
public sealed class LiveReading(string name, double maximum) : ObservableObject
{
    private string _value = "–";
    private string _unit = string.Empty;
    private double _graph = double.NaN;
    private double _share;
    private double _maximum = maximum;

    public string Name { get; } = name;

    public double Maximum { get => _maximum; set => SetProperty(ref _maximum, value); }

    public string Value { get => _value; private set => SetProperty(ref _value, value); }

    public string Unit { get => _unit; private set => SetProperty(ref _unit, value); }

    public double Graph { get => _graph; private set => SetProperty(ref _graph, value); }

    /// <summary>The reading as 0…1 for the ring.</summary>
    public double Share { get => _share; private set => SetProperty(ref _share, value); }

    public void Set(double? value, string unit, double? graph = null, string format = "0")
    {
        Value = value?.ToString(format, CultureInfo.CurrentCulture) ?? "–";
        Unit = value is null ? "not reported" : unit;
        Graph = graph ?? value ?? double.NaN;
        Share = double.IsNaN(Graph) || Maximum <= 0 ? 0 : Math.Clamp(Graph / Maximum, 0, 1);
    }
}

/// <summary>An app in the "using the most" list.</summary>
public sealed class AppRow : ObservableObject
{
    private AppUsage _usage;

    public AppRow(AppUsage usage, Action<AppUsage> close)
    {
        _usage = usage;
        CloseCommand = new RelayCommand(() => close(_usage), () => _usage.CanClose);
    }

    public AppUsage Usage
    {
        get => _usage;
        set
        {
            _usage = value;
            OnPropertyChanged(string.Empty);
            CloseCommand.NotifyCanExecuteChanged();
        }
    }

    public string Name => _usage.Name;

    /// <summary>Apps with more rights than avgstef do not show their load, so nothing is claimed about them.</summary>
    public string Cpu => _usage.CpuPercent is { } load ? Math.Max(0, load).ToString("0", CultureInfo.CurrentCulture) + "%" : "–";

    public string Memory => ByteFormatter.Format(_usage.MemoryBytes);

    public bool CanClose => _usage.CanClose;

    public IRelayCommand CloseCommand { get; }
}

/// <summary>
/// The first page: the last game with its footage and one Play button, what the PC is doing, the switches people reach
/// for most, and what needs attention.
/// </summary>
public sealed class HomeViewModel : ObservableObject, IPageLifecycle
{
    private const int RecentGames = 8;
    private const int AppRows = 6;

    private readonly GameLibraryViewModel _library;
    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _gaming;
    private readonly GameSessionStore _sessions;
    private readonly HudConfigStore _hud;
    private readonly MetricsHub _hub;
    private readonly IDisplayService _displays;
    private readonly ISystemInfoProvider _system;
    private readonly UpdateCenterService _updates;
    private readonly INavigationService _navigation;
    private readonly GamingViewModel _tools;
    private readonly FootageService _footage;
    private readonly AppUsageService _usage;
    private readonly IRunningProcesses _processes;
    private readonly IPowerModeSwitcher _power;
    private readonly PerformanceService _performance;
    private readonly PerformanceConfigStore _profiles;
    private readonly IConfirmationService _confirm;
    private readonly TimeProvider _time;
    private readonly DispatcherTimer _clock;
    private HomeGame? _selected;
    private string? _chosen;
    private string? _shownFor;
    private (string Device, string Name, int Before, DateTimeOffset Until)? _trial;
    private GameMedia _media = GameMedia.Empty;
    private IDisposable? _readings;
    private DateTimeOffset? _demoPlaying;
    private DisplayInfo? _display;
    private bool _keepAwake;
    private bool _measuring;
    private int _ticks;
    private string? _message;

    public HomeViewModel(
        GameLibraryViewModel library,
        GameBoostService boost,
        GamingConfigStore gaming,
        GameSessionStore sessions,
        HudConfigStore hud,
        MetricsHub hub,
        IDisplayService displays,
        ISystemInfoProvider system,
        UpdateCenterService updates,
        INavigationService navigation,
        GamingViewModel tools,
        FootageService footage,
        AppUsageService usage,
        IRunningProcesses processes,
        IPowerModeSwitcher power,
        IConfirmationService confirm,
        TimeProvider time,
        WidgetData extras,
        PerformanceService performance,
        PerformanceConfigStore profiles)
    {
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _performance.ProfileChanged += (_, _) => { OnPropertyChanged(nameof(ProfileNames)); OnPropertyChanged(nameof(ProfileIndex)); OnPropertyChanged(nameof(PowerIndex)); };
        Extras = extras ?? throw new ArgumentNullException(nameof(extras));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _gaming = gaming ?? throw new ArgumentNullException(nameof(gaming));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _hud = hud ?? throw new ArgumentNullException(nameof(hud));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _system = system ?? throw new ArgumentNullException(nameof(system));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _footage = footage ?? throw new ArgumentNullException(nameof(footage));
        _usage = usage ?? throw new ArgumentNullException(nameof(usage));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _time = time ?? throw new ArgumentNullException(nameof(time));

        PlayCommand = new RelayCommand(Play, () => _selected is not null);
        SelectCommand = new RelayCommand<HomeGame>(g =>
        {
            Selected = g;
            _chosen = g?.Item.Id;
        });
        AddGameCommand = _library.AddGameCommand;
        DetailsCommand = new RelayCommand(() =>
        {
            _library.SelectedGame = _selected?.Item;
            _navigation.NavigateTo(ModuleIds.Games);
        });

        _library.LibraryChanged += (_, _) => Rebuild();
        _footage.Replaced += (_, _) => { if (_selected is { } shown) { _ = LoadMediaAsync(shown); } };
        _boost.StateChanged += (_, _) => { RefreshPlay(); RefreshFixes(); };
        _sessions.Added += (_, _) => Rebuild();
        _updates.Changed += (_, _) => RefreshFixes();
        _hub.Updated += (_, _) => RefreshReadings();
        _gaming.Changed += (_, _) => OnPropertyChanged(nameof(BoostOn));
        _hud.Changed += (_, _) => OnPropertyChanged(nameof(OverlayOn));
        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => Tick();
    }

    // ------------------------------------------------------------------ Games

    public ObservableCollection<HomeGame> Games { get; } = [];


    public IRelayCommand PlayCommand { get; }

    public IRelayCommand<HomeGame> SelectCommand { get; }

    public IAsyncRelayCommand AddGameCommand { get; }

    public IRelayCommand DetailsCommand { get; }

    /// <summary>The games and, while there is room, a place to add one.</summary>
    public ObservableCollection<object> Tiles { get; } = [];

    /// <summary>Playtime of the week, drives and the last game; the desktop widgets show the same.</summary>
    public WidgetData Extras { get; }

    /// <summary>What avgstef knows about the chosen game.</summary>
    public IReadOnlyList<GameFact> Facts { get; private set; } = [];

    public HomeGame? Selected
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(_selected, value))
            {
                return;
            }

            if (_selected is not null)
            {
                _selected.IsSelected = false;
            }

            _selected = value;
            value.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasGames));
            PlayCommand.NotifyCanExecuteChanged();
            RefreshPlay();
            RefreshFacts();
            _ = LoadMediaAsync(value);
        }
    }

    public GameMedia Media { get => _media; private set { if (SetProperty(ref _media, value)) { OnPropertyChanged(nameof(MediaNote)); } } }

    /// <summary>Says where the moving picture comes from.</summary>
    public string MediaNote => _media.Source switch
    {
        FootageSource.OwnClip => "Your recording",
        FootageSource.Steam => "Trailer from Steam",
        FootageSource.MicrosoftStore => "Trailer from the Microsoft Store",
        FootageSource.Website => "From the game's website",
        _ => string.Empty,
    };

    public bool HasGames => _selected is not null;

    public string EmptyTitle => _boost.IsScanning && Games.Count == 0 ? "Looking for your games" : "No games found";

    public string EmptyText => _boost.IsScanning && Games.Count == 0
        ? "avgstef checks Steam, Epic, GOG, Xbox, Battle.net, EA, Ubisoft and Riot."
        : "Install a game from any launcher, or add one by choosing its program.";

    public string PlayLabel { get; private set; } = "Play";

    // ------------------------------------------------------------------ Live

    public LiveReading Processor { get; } = new("Processor", 100);

    public LiveReading Graphics { get; } = new("Graphics", 100);

    public LiveReading Memory { get; } = new("Memory", 100);

    public LiveReading Temperature { get; } = new("Temperature", 100);

    public IReadOnlyList<LiveReading> Readings => [Processor, Graphics, Memory, Temperature];

    public ObservableCollection<AppRow> Apps { get; } = [];

    // ------------------------------------------------------------------ Quick controls

    public IReadOnlyList<Choice<int>> RefreshRates { get; private set; } = [];

    public bool HasRefreshRates => RefreshRates.Count > 1;

    public Choice<int>? RefreshRate
    {
        get => _display is null ? null : RefreshRates.FirstOrDefault(r => r.Value == _display.CurrentRefreshRate);
        set
        {
            if (value is null || _display is null || value.Value == _display.CurrentRefreshRate)
            {
                return;
            }

            ChangeRate(_display, value.Value);
        }
    }

    /// <summary>The performance profiles by name, for the quick settings.</summary>
    public IReadOnlyList<string> ProfileNames => _profiles.Current.Profiles.Select(p => p.Name).ToList();

    public int ProfileIndex
    {
        get
        {
            var config = _profiles.Current;
            return config.Profiles.FindIndex(p => p.Id == config.Active);
        }

        set
        {
            var config = _profiles.Current;
            if (value >= 0 && value < config.Profiles.Count && config.Profiles[value].Id != config.Active)
            {
                _performance.Choose(config.Profiles[value].Id);
            }
        }
    }

    public IReadOnlyList<string> PowerModes { get; } = ["Quiet", "Balanced", "Fast"];

    public bool HasPowerMode => _power.Read() is not null;

    public int PowerIndex
    {
        get => (int)(_power.Read() ?? PowerMode.Balanced);
        set
        {
            if (value != PowerIndex)
            {
                Message = _power.Set((PowerMode)value) ? null : "Windows did not accept this power mode. It works only with the Balanced power plan.";
                OnPropertyChanged();
            }
        }
    }

    public bool BoostOn
    {
        get => _gaming.Current.BoostEnabled;
        set
        {
            if (value != BoostOn)
            {
                var config = _gaming.Current;
                config.BoostEnabled = value;
                _gaming.Save(config);
                RefreshFixes();
            }
        }
    }

    public bool OverlayOn { get => _hud.Current.Overlay.Enabled; set { if (value != OverlayOn) { _hud.Update(c => c.Overlay.Enabled = value); } } }

    public bool KeepAwake
    {
        get => _keepAwake;
        set
        {
            if (SetProperty(ref _keepAwake, value))
            {
                _power.KeepAwake(value);
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    // ------------------------------------------------------------------ Attention

    public ObservableCollection<WorthFixing> Fixes { get; } = [];

    public bool HasFixes => Fixes.Count > 0;

    public void OnNavigatedTo()
    {
        _library.OnShown();
        Rebuild();
        ReadDisplay();
        RefreshFixes();
        OnPropertyChanged(nameof(PowerIndex));
        Extras.RefreshDrives();
        _readings ??= _hub.Use(inBackground: false, ping: false);
        RefreshReadings();
        _ticks = 0;
        _clock.Start();
        _ = MeasureAppsAsync();
    }

    public void OnNavigatedFrom()
    {
        // Moving on to another page shows that the picture is fine.
        _trial = null;
        Message = null;
        _clock.Stop();
        _readings?.Dispose();
        _readings = null;
        _library.OnHidden();
    }

    private void Tick()
    {
        RefreshPlay();
        FollowTrial();
        if (++_ticks % 3 == 0 && !Resources.Controls.Pulse.IsSuspended)
        {
            _ = MeasureAppsAsync();
        }
    }

    private void Rebuild()
    {
        var now = _time.GetLocalNow();
        var last = _sessions.All.GroupBy(r => r.GameId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var items = _library.AllGames.Where(g => !g.IsIgnored)
            .OrderByDescending(g => last.TryGetValue(g.Id, out var r) ? r.Started : DateTimeOffset.MinValue)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(RecentGames)
            .ToList();
        string NoteOf(GameItemViewModel item) => last.TryGetValue(item.Id, out var report) ? PlayText.LastPlayed(report, now) : item.Subtitle;
        if (items.Count > 0 && items.SequenceEqual(Games.Select(g => g.Item)))
        {
            foreach (var game in Games)
            {
                game.Note = NoteOf(game.Item);
            }

            RefreshFacts();
            return;
        }

        Games.Clear();
        foreach (var item in items)
        {
            Games.Add(new HomeGame(item, NoteOf(item)));
        }

        Tiles.Clear();
        foreach (var game in Games)
        {
            Tiles.Add(game);
        }

        if (Games.Count is > 0 and < RecentGames)
        {
            Tiles.Add(new AddGameTile());
        }

        if (Games.Count == 0)
        {
            _selected = null;
            Media = GameMedia.Empty;
            OnPropertyChanged(nameof(Selected));
            PlayCommand.NotifyCanExecuteChanged();
        }
        else
        {
            // The game played last is on top, unless another one was picked by hand.
            Selected = Games.FirstOrDefault(g => g.Item.Id == _chosen) ?? Games[0];
        }

        OnPropertyChanged(nameof(HasGames));
        RefreshPlay();
    }

    private void RefreshFacts()
    {
        var reports = _selected is { } game ? _sessions.All.Where(r => string.Equals(r.GameId, game.Item.Id, StringComparison.OrdinalIgnoreCase)).ToList() : [];
        var facts = new List<GameFact>();
        if (reports.Count > 0)
        {
            facts.Add(new GameFact("Played", GameBoostService.FormatDuration(TimeSpan.FromMinutes(reports.Sum(r => r.Duration.TotalMinutes)))));
            facts.Add(new GameFact(reports.Count == 1 ? "Session" : "Sessions", reports.Count.ToString(CultureInfo.CurrentCulture)));
            if (reports.Select(r => r.GpuAverage).FirstOrDefault(g => g is not null) is { } load)
            {
                facts.Add(new GameFact("Graphics load", load.ToString("0", CultureInfo.CurrentCulture) + "%"));
            }
        }

        if (_selected?.Item.SizeBytes is { } bytes)
        {
            facts.Add(new GameFact("Size", ByteFormatter.Format(bytes)));
        }

        if (_selected is not null)
        {
            facts.Add(new GameFact("From", _selected.Item.LauncherName));
        }

        Facts = facts;
        OnPropertyChanged(nameof(Facts));
    }

    private async Task LoadMediaAsync(HomeGame game)
    {
        if (!string.Equals(_shownFor, game.Item.Id, StringComparison.OrdinalIgnoreCase))
        {
            _shownFor = game.Item.Id;
            Media = new GameMedia(game.Item.ArtPath, game.Item.Game.HeroPath, null, FootageSource.None, game.Item.Game.LogoPath);
        }

        var media = await _footage.VideoAsync(game.Item.Game);
        if (ReferenceEquals(game, _selected))
        {
            Media = media;
            _footage.Backdrop = media;
        }
    }

    private void Play()
    {
        if (_selected is not { } game)
        {
            return;
        }

        if (DemoMode.IsOn)
        {
            _demoPlaying = _demoPlaying is null ? _time.GetLocalNow() : null;
            RefreshPlay();
            return;
        }

        _library.LaunchCommand.Execute(game.Item);
        Message = _library.LaunchFailed ? _library.Message : null;
    }

    private void RefreshPlay()
    {
        var since = _demoPlaying ?? (_boost.ActiveGame is { } active && active.Id == _selected?.Item.Id ? _boost.ActiveSince : null);
        var label = "Play";
        if (since is { } start)
        {
            var time = _time.GetLocalNow() - start;
            label = string.Create(CultureInfo.CurrentCulture, $"{(DemoMode.IsOn ? "Stop demo" : "Playing")} {(int)time.TotalMinutes}:{time.Seconds:00}");
        }

        if (label != PlayLabel)
        {
            PlayLabel = label;
            OnPropertyChanged(nameof(PlayLabel));
        }

        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void RefreshReadings()
    {
        var now = _hub.Latest;
        if (now.Cpu is null)
        {
            // The first load figures need two samples; until then nothing is claimed.
            return;
        }

        Processor.Set(now.Cpu, "%");
        Graphics.Set(now.Gpu, "%");
        Memory.Set(now.MemoryUsedGb, now.MemoryTotalGb is { } total ? string.Create(CultureInfo.CurrentCulture, $"of {total:0} GB") : string.Empty, now.MemoryPercent, "0.0");
        Temperature.Set(now.GpuTemperature, "°C");
    }

    private async Task MeasureAppsAsync()
    {
        if (_measuring)
        {
            return;
        }

        _measuring = true;
        try
        {
            var usage = await Task.Run(() => _usage.Measure(AppRows));
            while (Apps.Count > usage.Count)
            {
                Apps.RemoveAt(Apps.Count - 1);
            }

            for (var i = 0; i < usage.Count; i++)
            {
                if (i < Apps.Count)
                {
                    Apps[i].Usage = usage[i];
                }
                else
                {
                    Apps.Add(new AppRow(usage[i], u => _ = CloseAsync(u)));
                }
            }
        }
        finally
        {
            _measuring = false;
        }
    }

    private async Task CloseAsync(AppUsage app)
    {
        if (!await _confirm.ConfirmAsync($"Close {app.Name}?", "avgstef asks it to close, like clicking its X. If it has unsaved work, it can still ask you to save.", "Close it"))
        {
            return;
        }

        Message = DemoMode.IsOn ? "This is the demo, so nothing was closed."
            : _processes.RequestClose(app.ProcessName) > 0 ? null
            : $"{app.Name} has no window to close.";
        await Task.Delay(800);
        await MeasureAppsAsync();
    }

    /// <summary>Changes the refresh rate and puts it back by itself unless it is kept, in case the screen stays dark.</summary>
    private void ChangeRate(DisplayInfo display, int rate)
    {
        var before = _trial is { } running && running.Device == display.DeviceName ? running.Before : display.CurrentRefreshRate;
        var result = _displays.SetRefreshRate(display.DeviceName, rate);
        Message = result.Succeeded ? null : result.Message;
        if (result.Succeeded)
        {
            _trial = rate == before ? null : (display.DeviceName, display.FriendlyName, before, _time.GetLocalNow().AddSeconds(DisplayCheckViewModel.RevertSeconds));
        }

        ReadDisplay();
        RefreshFixes();
    }

    private void KeepRate()
    {
        _trial = null;
        RefreshFixes();
    }

    private void FollowTrial()
    {
        if (_trial is not { } trial)
        {
            return;
        }

        if (_time.GetLocalNow() >= trial.Until)
        {
            _trial = null;
            var result = _displays.SetRefreshRate(trial.Device, trial.Before);
            Message = result.Succeeded ? $"Back to {trial.Before} Hz." : result.Message;
            ReadDisplay();
            RefreshFixes();
        }
        else if (Fixes.Count > 0)
        {
            Fixes[0].Text = TrialText(trial);
        }
    }

    private string TrialText((string Device, string Name, int Before, DateTimeOffset Until) trial)
        => $"Does {trial.Name} look right? It goes back to {trial.Before} Hz in {Math.Max(0, (int)Math.Ceiling((trial.Until - _time.GetLocalNow()).TotalSeconds))} s";

    private void ReadDisplay()
    {
        _display = _displays.List() is { Count: > 0 } all ? all.FirstOrDefault(d => d.IsPrimary) ?? all[0] : null;
        RefreshRates = _display is null ? [] : _display.AvailableRefreshRates.Append(_display.CurrentRefreshRate).Distinct().OrderDescending().Select(r => new Choice<int>(r, $"{r} Hz")).ToList();
        OnPropertyChanged(nameof(RefreshRates));
        OnPropertyChanged(nameof(HasRefreshRates));
        OnPropertyChanged(nameof(RefreshRate));
    }

    private void RefreshFixes()
    {
        Fixes.Clear();
        if (_trial is { } trial)
        {
            Fixes.Add(new WorthFixing(TrialText(trial), "Keep it", KeepRate));
        }

        foreach (var display in _displays.List().Where(d => d.IsBelowMaximum && d.DeviceName != _trial?.Device))
        {
            Fixes.Add(new WorthFixing(
                $"{display.FriendlyName} runs at {display.CurrentRefreshRate} Hz but can do {display.MaxRefreshRate} Hz",
                $"Use {display.MaxRefreshRate} Hz",
                () => ChangeRate(display, display.MaxRefreshRate)));
        }

        if (_updates.UnpinnedUpdates.Count is > 0 and var updates)
        {
            Fixes.Add(new WorthFixing(updates == 1 ? "1 app has an update" : $"{updates} apps have updates", "Review", () => _navigation.NavigateTo(ModuleIds.Updates)));
        }

        foreach (var drive in _system.GetFixedDrives().Where(d => d.FreePercent < 10))
        {
            Fixes.Add(new WorthFixing($"Drive {drive.RootPath.TrimEnd('\\')} has only {ByteFormatter.Format(drive.FreeBytes)} left", "Free up space", () => _navigation.NavigateTo(ModuleIds.Maintenance)));
        }

        OnPropertyChanged(nameof(HasFixes));
    }
}
