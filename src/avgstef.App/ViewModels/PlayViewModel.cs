using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>A game on the Play page: the library entry plus its light and its last session.</summary>
public sealed class PlayGame(GameItemViewModel item, string note, int order) : ObservableObject
{
    private GameLook _look = GameLook.For(item.Name);
    private bool _isSelected;

    public GameItemViewModel Item { get; } = item;

    public string Name => Item.Name;

    public string LauncherName => Item.LauncherName;

    public string? ArtPath => Item.ArtPath;

    public bool HasArt => Item.HasArt;

    public string Note { get; } = note;

    public int EntranceDelay { get; } = 140 + (Math.Min(order, 14) * 45);

    public GameLook Look { get => _look; set => SetProperty(ref _look, value); }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>Something avgstef noticed that takes one click to deal with.</summary>
public sealed class WorthFixing(string text, string action, Action run)
{
    public string Text { get; } = text;

    public string Action { get; } = action;

    public IRelayCommand Command { get; } = new RelayCommand(run);
}

/// <summary>One live reading with its graph.</summary>
public sealed class LiveReading(string name, double maximum) : ObservableObject
{
    private string _value = "–";
    private string _unit = "reading";
    private double _graph = double.NaN;

    public string Name { get; } = name;

    public double Maximum { get; } = maximum;

    public string Value { get => _value; private set => SetProperty(ref _value, value); }

    public string Unit { get => _unit; private set => SetProperty(ref _unit, value); }

    public double Graph { get => _graph; private set => SetProperty(ref _graph, value); }

    public void Set(double? value, string unit, double? graph = null, string format = "0")
    {
        Value = value?.ToString(format, CultureInfo.CurrentCulture) ?? "–";
        Unit = value is null ? "not reported" : unit;
        Graph = graph ?? value ?? double.NaN;
    }
}

/// <summary>The first page: the last game with one big Play button, live readings, the library and what is worth fixing.</summary>
public sealed class PlayViewModel : ObservableObject, IPageLifecycle
{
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
    private readonly GamingViewModel _gamingPage;
    private readonly RoomLight _light;
    private readonly LaunchShow _show;
    private readonly TimeProvider _time;
    private readonly DispatcherTimer _clock;
    private PlayGame? _selected;
    private IDisposable? _readings;
    private DateTimeOffset? _demoPlaying;

    public PlayViewModel(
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
        GamingViewModel gamingPage,
        RoomLight light,
        LaunchShow show,
        TimeProvider time)
    {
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
        _gamingPage = gamingPage ?? throw new ArgumentNullException(nameof(gamingPage));
        _light = light ?? throw new ArgumentNullException(nameof(light));
        _show = show ?? throw new ArgumentNullException(nameof(show));
        _time = time ?? throw new ArgumentNullException(nameof(time));

        PlayCommand = new AsyncRelayCommand(PlayAsync, () => _selected is not null);
        SelectCommand = new RelayCommand<PlayGame>(g => Selected = g);
        AddGameCommand = _library.AddGameCommand;
        GameSettingsCommand = new RelayCommand(() =>
        {
            _library.SelectedGame = _selected?.Item;
            OpenGaming("Library");
        });
        AllGamesCommand = new RelayCommand(() => OpenGaming("Library"));

        _library.Games.CollectionChanged += (_, _) => Rebuild();
        _boost.StateChanged += (_, _) => { RefreshState(); RefreshFixes(); };
        _sessions.Added += (_, _) => Rebuild();
        _updates.Changed += (_, _) => RefreshFixes();
        _hub.Updated += (_, _) => RefreshReadings();
        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => RefreshState();
    }

    public ObservableCollection<PlayGame> Games { get; } = [];

    public ObservableCollection<WorthFixing> Fixes { get; } = [];

    public LiveReading Processor { get; } = new("Processor", 100);

    public LiveReading Graphics { get; } = new("Graphics", 100);

    public LiveReading Memory { get; } = new("Memory", 100);

    public LiveReading Temperature { get; } = new("Graphics temperature", 100);

    public IReadOnlyList<LiveReading> Readings => [Processor, Graphics, Memory, Temperature];

    public IAsyncRelayCommand PlayCommand { get; }

    public IRelayCommand<PlayGame> SelectCommand { get; }

    public IAsyncRelayCommand AddGameCommand { get; }

    public IRelayCommand GameSettingsCommand { get; }

    public IRelayCommand AllGamesCommand { get; }

    public PlayGame? Selected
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
            _light.Game = value.Look;
            _ = LightFromCoverAsync(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasGames));
            PlayCommand.NotifyCanExecuteChanged();
            RefreshState();
        }
    }

    public bool HasGames => _selected is not null;

    public bool IsLooking => _boost.IsScanning && Games.Count == 0;

    public string EmptyTitle => IsLooking ? "Looking for your games" : "No games found yet";

    public string EmptyText => IsLooking
        ? "avgstef checks Steam, Epic, GOG, Xbox, Battle.net, EA, Ubisoft and Riot."
        : "Install a game from any launcher, or add one yourself by choosing its program.";

    /// <summary>Portrait tiles when covers were found, wide ones for drawn scenes.</summary>
    public double TileWidth => Games.Any(g => g.HasArt) ? 138 : 150;

    public double TileHeight => Games.Any(g => g.HasArt) ? 184 : 100;

    public string PlayLabel { get; private set; } = "Play";

    public string FixTitle => Fixes.Count == 0 ? "All good. Nothing to fix." : "Worth fixing";

    public bool HasFixes => Fixes.Count > 0;

    public void OnNavigatedTo()
    {
        _library.OnShown();
        Rebuild();
        RefreshFixes();
        _readings ??= _hub.Use(inBackground: false, ping: false);
        RefreshReadings();
        _clock.Start();
    }

    public void OnNavigatedFrom()
    {
        _clock.Stop();
        _readings?.Dispose();
        _readings = null;
        _library.OnHidden();
    }

    private void Rebuild()
    {
        var now = _time.GetLocalNow();
        var reports = _sessions.All;
        var last = reports.GroupBy(r => r.GameId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var items = _library.Games.Where(g => !g.IsIgnored)
            .OrderByDescending(g => last.TryGetValue(g.Id, out var r) ? r.Started : DateTimeOffset.MinValue)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (items.SequenceEqual(Games.Select(g => g.Item)) && items.Count > 0)
        {
            return;
        }

        var selected = _selected?.Item.Id;
        Games.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            var note = last.TryGetValue(items[i].Id, out var report)
                ? $"{PlayText.LastPlayed(report, now)}. {report.Findings.FirstOrDefault()}".TrimEnd()
                : $"Ready to play from {items[i].LauncherName}.";
            Games.Add(new PlayGame(items[i], note, i));
        }

        Selected = Games.FirstOrDefault(g => g.Item.Id == selected) ?? Games.FirstOrDefault();
        if (Games.Count == 0)
        {
            _selected = null;
            OnPropertyChanged(nameof(Selected));
        }

        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(TileWidth));
        OnPropertyChanged(nameof(TileHeight));
        RefreshState();
    }

    private async Task LightFromCoverAsync(PlayGame game)
    {
        if (game.ArtPath is not { } path)
        {
            return;
        }

        if (await Task.Run(() => GameLook.LightOf(path)) is { } light)
        {
            game.Look = game.Look.LitBy(light);
            if (ReferenceEquals(game, _selected))
            {
                _light.Game = game.Look;
            }
        }
    }

    private async Task PlayAsync()
    {
        if (_selected is not { } game)
        {
            return;
        }

        if (_demoPlaying is not null)
        {
            _demoPlaying = null;
            RefreshState();
            return;
        }

        var steps = new List<string>();
        if (_gaming.Current.BoostEnabled || DemoMode.IsOn)
        {
            steps.Add("Game Boost ready");
        }

        if (_hud.Current.Overlay.Enabled || DemoMode.IsOn)
        {
            steps.Add("Overlay ready");
        }

        steps.Add(game.Item.IsCustom ? "Starting the game" : $"Opening {game.LauncherName}");
        await _show.PlayAsync(game.Name, game.Look, steps, () =>
        {
            if (DemoMode.IsOn)
            {
                _demoPlaying = _time.GetLocalNow();
                RefreshState();
            }
            else
            {
                _library.LaunchCommand.Execute(game.Item);
            }
        });
    }

    private void RefreshState()
    {
        var since = _demoPlaying ?? (_boost.ActiveGame is { } active && active.Id == _selected?.Item.Id ? _boost.ActiveSince : null);
        var label = since is { } start
            ? string.Create(CultureInfo.CurrentCulture, $"{(DemoMode.IsOn ? "Close game" : "Playing")}  {(int)(_time.GetLocalNow() - start).TotalMinutes}:{(_time.GetLocalNow() - start).Seconds:00}")
            : "Play";
        if (label != PlayLabel)
        {
            PlayLabel = label;
            OnPropertyChanged(nameof(PlayLabel));
        }

        OnPropertyChanged(nameof(IsLooking));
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

    private void RefreshFixes()
    {
        Fixes.Clear();
        foreach (var display in _displays.List().Where(d => d.IsBelowMaximum))
        {
            Fixes.Add(new WorthFixing(
                $"{display.FriendlyName} runs at {display.CurrentRefreshRate} Hz but can do {display.MaxRefreshRate} Hz.",
                "Open display check",
                () => OpenGaming("Display")));
        }

        if (_updates.UnpinnedUpdates.Count is > 0 and var updates)
        {
            Fixes.Add(new WorthFixing(updates == 1 ? "1 app has an update." : $"{updates} apps have updates.", "Review updates", () => _navigation.NavigateTo(ModuleIds.Updates)));
        }

        foreach (var drive in _system.GetFixedDrives().Where(d => d.FreePercent < 10))
        {
            Fixes.Add(new WorthFixing($"Drive {drive.RootPath.TrimEnd('\\')} is almost full.", "Free up space", () => _navigation.NavigateTo(ModuleIds.Maintenance)));
        }

        if (!_gaming.Current.BoostEnabled)
        {
            Fixes.Add(new WorthFixing("Game Boost is off. It gives games priority and puts everything back afterwards.", "Turn on", () =>
            {
                var config = _gaming.Current;
                config.BoostEnabled = true;
                _gaming.Save(config);
                RefreshFixes();
            }));
        }

        OnPropertyChanged(nameof(FixTitle));
        OnPropertyChanged(nameof(HasFixes));
    }

    private void OpenGaming(string section)
    {
        _gamingPage.ShowSection(section);
        _navigation.NavigateTo(ModuleIds.Gaming);
    }
}
