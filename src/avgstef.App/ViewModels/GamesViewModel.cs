using System.ComponentModel;
using System.Globalization;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One past session in a game's details.</summary>
public sealed record SessionRow(string When, string Length, string Load, string Finding);

/// <summary>A tool on the Games page, such as the ping test.</summary>
public sealed record GameTool(string Name, string IconKey, IRelayCommand Open);

/// <summary>The library as a list, with everything about the chosen game next to it.</summary>
public sealed class GamesViewModel : ObservableObject, IPageLifecycle
{
    private static readonly Choice<int> KeepRate = new(0, "Don't change");
    private static readonly Choice<string> KeepProfile = new(string.Empty, "Don't change");

    private readonly GameSessionStore _sessions;
    private readonly GamingConfigStore _config;
    private readonly IDisplayService _displays;
    private readonly PerformanceConfigStore _performance;
    private readonly FootageService _footage;
    private readonly IFileDialogService _files;
    private readonly TimeProvider _time;
    private GameMedia _media = GameMedia.Empty;
    private string? _shownFor;

    public GamesViewModel(
        GameLibraryViewModel library,
        GameSessionStore sessions,
        GamingConfigStore config,
        IDisplayService displays,
        FootageService footage,
        IFileDialogService files,
        INavigationService navigation,
        GamingViewModel tools,
        TimeProvider time,
        PerformanceConfigStore performance)
    {
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        Library = library ?? throw new ArgumentNullException(nameof(library));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _footage = footage ?? throw new ArgumentNullException(nameof(footage));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(tools);
        _time = time ?? throw new ArgumentNullException(nameof(time));

        GameTool Tool(string name, string icon, GamingTab tab) => new(name, icon, new RelayCommand(() =>
        {
            tools.SelectedTab = tab;
            navigation.NavigateTo(ModuleIds.Gaming);
        }));
        Tools =
        [
            Tool("Game Boost", "Icon.Rocket", GamingTab.Boost),
            Tool("Display check", "Icon.Monitor", GamingTab.Display),
            Tool("Ping test", "Icon.Network", GamingTab.Network),
            Tool("Controller test", "Icon.Gamepad", GamingTab.Input),
            Tool("Clear game caches", "Icon.Trash", GamingTab.Cleanup),
        ];
        ChooseClipCommand = new RelayCommand(ChooseClip, () => Library.HasSelection);
        AutomaticClipCommand = new RelayCommand(() => UseClip(null), () => HasOwnClip);
        Library.PropertyChanged += OnLibraryChanged;
        _footage.Replaced += (_, _) => _ = LoadMediaAsync();
        _sessions.Added += (_, _) => RefreshDetails();
    }

    public GameLibraryViewModel Library { get; }

    public IReadOnlyList<GameTool> Tools { get; }

    public IRelayCommand ChooseClipCommand { get; }

    public IRelayCommand AutomaticClipCommand { get; }

    public GameMedia Media { get => _media; private set => SetProperty(ref _media, value); }

    public bool HasOwnClip => Library.SelectedGame is { } game && _config.Current.Clips.ContainsKey(game.Id);

    public IReadOnlyList<SessionRow> Sessions { get; private set; } = [];

    public bool HasSessions => Sessions.Count > 0;

    /// <summary>"41 h played, last on Sunday" or that nothing was recorded yet.</summary>
    public string PlayedText { get; private set; } = string.Empty;

    public IReadOnlyList<Choice<int>> RefreshRates { get; private set; } = [KeepRate];

    /// <summary>The refresh rate avgstef switches to while this game runs.</summary>
    public Choice<int> RefreshRate
    {
        get => Library.SelectedGame is { } game && _config.Current.RefreshRates.TryGetValue(game.Id, out var rate)
            ? RefreshRates.FirstOrDefault(r => r.Value == rate) ?? KeepRate
            : KeepRate;
        set
        {
            if (value is null || Library.SelectedGame is not { } game || value == RefreshRate)
            {
                return;
            }

            var config = _config.Current;
            config.RefreshRates.Remove(game.Id);
            if (value.Value > 0)
            {
                config.RefreshRates[game.Id] = value.Value;
            }

            _config.Save(config);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<Choice<string>> Profiles { get; private set; } = [KeepProfile];

    /// <summary>The performance profile avgstef uses while this game runs.</summary>
    public Choice<string> Profile
    {
        get => Library.SelectedGame is { } game && _performance.Current.Games.TryGetValue(game.Id, out var id)
            ? Profiles.FirstOrDefault(p => p.Value == id) ?? KeepProfile
            : KeepProfile;
        set
        {
            if (value is null || Library.SelectedGame is not { } game || value == Profile)
            {
                return;
            }

            _performance.Update(c =>
            {
                c.Games.Remove(game.Id);
                if (value.Value.Length > 0)
                {
                    c.Games[game.Id] = value.Value;
                }
            });
            OnPropertyChanged();
        }
    }

    public void OnNavigatedTo()
    {
        Profiles = [KeepProfile, .. _performance.Current.Profiles.Select(p => new Choice<string>(p.Id, p.Name))];
        OnPropertyChanged(nameof(Profiles));
        Library.OnShown();
        RefreshRates = [KeepRate, .. (_displays.List().FirstOrDefault(d => d.IsPrimary)?.AvailableRefreshRates ?? []).OrderDescending().Select(r => new Choice<int>(r, $"{r} Hz"))];
        OnPropertyChanged(nameof(RefreshRates));
        SelectFirst();
        RefreshDetails();
    }

    public void OnNavigatedFrom() => Library.OnHidden();

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameLibraryViewModel.SelectedGame))
        {
            RefreshDetails();
        }
        else if (e.PropertyName == nameof(GameLibraryViewModel.GameCount))
        {
            SelectFirst();
        }
    }

    private void SelectFirst()
    {
        if (Library.SelectedGame is null && Library.Games.Count > 0)
        {
            var last = _sessions.All.Select(r => Library.Games.FirstOrDefault(g => string.Equals(g.Id, r.GameId, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(g => g is not null);
            Library.SelectedGame = last ?? Library.Games[0];
        }
    }

    private void RefreshDetails()
    {
        var game = Library.SelectedGame;
        var reports = game is null ? [] : _sessions.All.Where(r => string.Equals(r.GameId, game.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        var now = _time.GetLocalNow();
        Sessions = reports.Take(5).Select(r => new SessionRow(
            r.Started.LocalDateTime.ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture),
            GameBoostService.FormatDuration(r.Duration),
            r.FpsAverage is { } fps ? string.Create(CultureInfo.CurrentCulture, $"{fps:0} FPS") : r.GpuAverage is { } gpu ? string.Create(CultureInfo.CurrentCulture, $"{gpu:0}% graphics") : "–",
            r.Comparison ?? r.Findings.FirstOrDefault() ?? string.Empty)).ToList();
        PlayedText = reports.Count == 0 ? "No sessions recorded yet"
            : $"{GameBoostService.FormatDuration(TimeSpan.FromMinutes(reports.Sum(r => r.Duration.TotalMinutes)))} recorded. {PlayText.LastPlayed(reports[0], now)}.";
        OnPropertyChanged(nameof(Sessions));
        OnPropertyChanged(nameof(HasSessions));
        OnPropertyChanged(nameof(PlayedText));
        OnPropertyChanged(nameof(RefreshRate));
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(HasOwnClip));
        ChooseClipCommand.NotifyCanExecuteChanged();
        AutomaticClipCommand.NotifyCanExecuteChanged();
        _ = LoadMediaAsync();
    }

    private async Task LoadMediaAsync()
    {
        if (Library.SelectedGame is not { } game)
        {
            _shownFor = null;
            Media = GameMedia.Empty;
            return;
        }

        if (!string.Equals(_shownFor, game.Id, StringComparison.OrdinalIgnoreCase))
        {
            _shownFor = game.Id;
            Media = new GameMedia(game.ArtPath, game.Game.HeroPath, null, FootageSource.None, game.Game.LogoPath);
        }

        var media = await _footage.VideoAsync(game.Game);
        if (ReferenceEquals(game, Library.SelectedGame))
        {
            Media = media;
            _footage.Backdrop = media;
        }
    }

    private void ChooseClip()
    {
        if (_files.PickFile("Choose a video of this game", "Videos (*.mp4;*.mov;*.m4v;*.mkv;*.webm)|*.mp4;*.mov;*.m4v;*.mkv;*.webm") is { } path)
        {
            UseClip(path);
        }
    }

    private void UseClip(string? path)
    {
        if (Library.SelectedGame is { } game)
        {
            _footage.Choose(game.Game, path);
            RefreshDetails();
        }
    }
}
