using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using avgstef.App.Services;
using avgstef.Core.Formatting;
using avgstef.Core.Gaming;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>A value with a label for combo boxes and segmented choices.</summary>
public sealed record Choice<T>(T Value, string Name, string? Description = null)
{
    public override string ToString() => Name;
}

/// <summary>One game tile in the library.</summary>
public sealed class GameItemViewModel : ObservableObject
{
    private GameInfo _game;
    private ImageSource? _icon;
    private string? _cover;
    private long? _sizeBytes;
    private bool _isRunning;
    private bool _isIgnored;
    private bool _isBoostSelected;

    public GameItemViewModel(GameInfo game)
    {
        _game = game;
        _sizeBytes = game.SizeBytes;
    }

    public GameInfo Game
    {
        get => _game;
        set
        {
            if (SetProperty(ref _game, value))
            {
                OnPropertyChanged(string.Empty);
            }
        }
    }

    public string Id => _game.Id;

    public string Name => _game.Name;

    public string LauncherName => _game.LauncherName;

    /// <summary>Set when a cover was found somewhere else than in the launcher's own files.</summary>
    public string? Cover
    {
        get => _cover;
        set
        {
            if (SetProperty(ref _cover, value))
            {
                OnPropertyChanged(nameof(ArtPath));
                OnPropertyChanged(nameof(HasArt));
                OnPropertyChanged(nameof(HasIcon));
                OnPropertyChanged(nameof(ShowInitial));
            }
        }
    }

    public string? ArtPath => _cover ?? _game.ArtPath;

    public bool HasArt => ArtPath is not null;

    public ImageSource? Icon { get => _icon; set { if (SetProperty(ref _icon, value)) { OnPropertyChanged(nameof(HasIcon)); OnPropertyChanged(nameof(ShowInitial)); } } }

    public bool HasIcon => !HasArt && _icon is not null;

    public bool ShowInitial => !HasArt && _icon is null;

    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[0].ToString().ToUpper(CultureInfo.CurrentCulture);

    public long? SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (SetProperty(ref _sizeBytes, value))
            {
                OnPropertyChanged(nameof(SizeText));
                OnPropertyChanged(nameof(Subtitle));
            }
        }
    }

    public string SizeText => _sizeBytes is { } bytes ? ByteFormatter.Format(bytes) : "Size not known yet";

    public string Subtitle => _sizeBytes is { } bytes ? $"{LauncherName}, {ByteFormatter.Format(bytes)}" : LauncherName;

    public string ExecutableText => _game.ExecutablePath ?? "Program not found; choose it below for per-game settings";

    public bool HasExecutable => _game.ExecutablePath is not null;

    public bool IsCustom => _game.Launcher == GameLauncher.Custom;

    public bool HasStorePage => _game.StoreUri is not null;

    public bool IsRunning { get => _isRunning; set => SetProperty(ref _isRunning, value); }

    /// <summary>"Not a game": never starts a session.</summary>
    public bool IsIgnored { get => _isIgnored; set => SetProperty(ref _isIgnored, value); }

    public bool IsBoostSelected { get => _isBoostSelected; set => SetProperty(ref _isBoostSelected, value); }

    public bool Matches(string search, string? launcher)
        => (launcher is null || string.Equals(LauncherName, launcher, StringComparison.Ordinal))
           && (search.Length == 0 || Name.Contains(search, StringComparison.CurrentCultureIgnoreCase));
}

/// <summary>
/// The game library: every installed game from Steam, Epic, GOG, Xbox, Battle.net, EA, Ubisoft, Riot and games you
/// add, with per-game Windows settings (GPU, fullscreen optimizations, DPI, CPU priority).
/// </summary>
public sealed class GameLibraryViewModel : ObservableObject
{
    private const string AllLaunchers = "All";

    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _config;
    private readonly IGameSettingsStore _settings;
    private readonly IShellLauncher _launcher;
    private readonly IFileDialogService _files;
    private readonly IConfirmationService _confirm;
    private readonly INotificationService _notifications;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<GameLibraryViewModel> _logger;
    private readonly FootageService? _footage;
    private readonly List<GameItemViewModel> _all = [];
    private readonly HashSet<string> _measured = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _sizes;

    private string _searchText = string.Empty;
    private string _launcherFilter = AllLaunchers;
    private GameItemViewModel? _selected;
    private Choice<GpuPreference> _editGpu;
    private bool _editFullscreen;
    private Choice<DpiOverride> _editDpi;
    private Choice<GamePriority> _editPriority;
    private GameSettings _savedSettings = GameSettings.Default;
    private string? _message;
    private bool _syncing;

    public GameLibraryViewModel(
        GameBoostService boost,
        GamingConfigStore config,
        IGameSettingsStore settings,
        IShellLauncher launcher,
        IFileDialogService files,
        IConfirmationService confirm,
        INotificationService notifications,
        ISystemInfoProvider systemInfo,
        ILogger<GameLibraryViewModel> logger,
        FootageService? footage = null)
    {
        _footage = footage;
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        GpuChoices =
        [
            new(GpuPreference.Default, "Let Windows decide"),
            new(GpuPreference.HighPerformance, "High performance GPU", "The dedicated graphics card on laptops with two GPUs."),
            new(GpuPreference.PowerSaving, "Power saving GPU", "The integrated graphics: cooler and quieter, slower in games."),
        ];
        DpiChoices =
        [
            new(DpiOverride.None, "Off"),
            new(DpiOverride.Application, "Application", "The game scales itself: sharp, but menus may be small."),
            new(DpiOverride.System, "System", "Windows stretches the game: can look blurry."),
            new(DpiOverride.SystemEnhanced, "System (Enhanced)", "Windows scales text sharply; only some games support it."),
        ];
        PriorityChoices =
        [
            new(GamePriority.Normal, "Normal"),
            new(GamePriority.AboveNormal, "Above normal"),
            new(GamePriority.High, "High"),
        ];
        _editGpu = GpuChoices[0];
        _editDpi = DpiChoices[0];
        _editPriority = PriorityChoices[0];

        RescanCommand = new AsyncRelayCommand(() => _boost.RescanAsync(), () => !_boost.IsScanning);
        AddGameCommand = new AsyncRelayCommand(AddGameAsync);
        LaunchCommand = new RelayCommand<GameItemViewModel?>(Launch);
        OpenFolderCommand = new RelayCommand(() => Report(_launcher.OpenFolder(_selected?.Game.InstallPath ?? string.Empty).Message), () => _selected is not null);
        OpenStoreCommand = new RelayCommand(() => Report(_launcher.OpenUri(_selected?.Game.StoreUri ?? string.Empty).Message), () => _selected?.HasStorePage == true);
        SaveSettingsCommand = new RelayCommand(SaveSettings, () => _selected?.HasExecutable == true && IsSettingsDirty);
        ResetSettingsCommand = new RelayCommand(ResetSettings, () => _selected?.HasExecutable == true && !_savedSettings.IsDefault);
        ChangeExecutableCommand = new RelayCommand(ChangeExecutable, () => _selected is not null);
        RemoveCustomCommand = new AsyncRelayCommand(RemoveCustomAsync, () => _selected?.IsCustom == true);
        SelectLauncherCommand = new RelayCommand<DriverClassFilter>(f => { if (f is not null) { LauncherFilter = f.Name; } });

        _boost.StateChanged += (_, _) => Sync();
    }

    public ObservableCollection<GameItemViewModel> Games { get; } = [];

    /// <summary>Every game, no matter what is typed in the search box. Home and the widgets use this.</summary>
    public IReadOnlyList<GameItemViewModel> AllGames => _all;

    /// <summary>Raised when games were added, removed or marked as "not a game".</summary>
    public event EventHandler? LibraryChanged;

    /// <summary>True when the last start did not work; <see cref="Message"/> says why.</summary>
    public bool LaunchFailed { get; private set; }

    public ObservableCollection<DriverClassFilter> Launchers { get; } = [];

    public IReadOnlyList<Choice<GpuPreference>> GpuChoices { get; }

    public IReadOnlyList<Choice<DpiOverride>> DpiChoices { get; }

    public IReadOnlyList<Choice<GamePriority>> PriorityChoices { get; }

    public IAsyncRelayCommand RescanCommand { get; }

    public IAsyncRelayCommand AddGameCommand { get; }

    public IRelayCommand<GameItemViewModel?> LaunchCommand { get; }

    public IRelayCommand OpenFolderCommand { get; }

    public IRelayCommand OpenStoreCommand { get; }

    public IRelayCommand SaveSettingsCommand { get; }

    public IRelayCommand ResetSettingsCommand { get; }

    public IRelayCommand ChangeExecutableCommand { get; }

    public IAsyncRelayCommand RemoveCustomCommand { get; }

    public IRelayCommand<DriverClassFilter> SelectLauncherCommand { get; }

    public bool IsScanning => _boost.IsScanning;

    public bool IsEmpty => _boost.HasScanned && !_boost.IsScanning && _all.Count == 0;

    public int GameCount => _all.Count;

    public string Summary => _boost.IsScanning && _all.Count == 0
        ? "Looking for games in Steam, Epic, GOG, Xbox, Battle.net, EA, Ubisoft and Riot…"
        : _all.Count == 0
            ? "No games found yet."
            : $"{_all.Count.ToString(CultureInfo.CurrentCulture)} games from {_all.Select(g => g.LauncherName).Distinct().Count().ToString(CultureInfo.CurrentCulture)} launcher(s)"
              + (_all.Any(g => g.SizeBytes is not null) ? $" · {ByteFormatter.Format(_all.Sum(g => g.SizeBytes ?? 0))}" : string.Empty);

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    public string LauncherFilter
    {
        get => _launcherFilter;
        set
        {
            if (SetProperty(ref _launcherFilter, value ?? AllLaunchers))
            {
                foreach (var chip in Launchers)
                {
                    chip.IsSelected = chip.Name == _launcherFilter;
                }

                ApplyFilter();
            }
        }
    }

    public GameItemViewModel? SelectedGame
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                LoadSelectedSettings();
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectedIsDetected));
                OnPropertyChanged(nameof(SelectedIsBoosted));
                OnPropertyChanged(nameof(PriorityNote));
                OnPropertyChanged(nameof(ShowBoostToggle));
                NotifyCommands();
            }
        }
    }

    public bool HasSelection => _selected is not null;

    // ------------------------------------------------------------------ Per-game settings

    public Choice<GpuPreference> EditGpu { get => _editGpu; set { if (value is not null && SetProperty(ref _editGpu, value)) { OnEdited(); } } }

    public bool EditFullscreenOptimizationsOff { get => _editFullscreen; set { if (SetProperty(ref _editFullscreen, value)) { OnEdited(); } } }

    public Choice<DpiOverride> EditDpi { get => _editDpi; set { if (value is not null && SetProperty(ref _editDpi, value)) { OnEdited(); } } }

    public Choice<GamePriority> EditPriority { get => _editPriority; set { if (value is not null && SetProperty(ref _editPriority, value)) { OnEdited(); } } }

    public bool IsSettingsDirty => CurrentEdit() != _savedSettings;

    public string PriorityNote => _selected?.Game.ExecutablePath is { } exe
        ? $"Windows applies the priority to every program named {Path.GetFileName(exe)}." + (_systemInfo.IsProcessElevated() ? string.Empty : " Changing it needs avgstef to run as administrator.")
        : string.Empty;

    /// <summary>When off, the game never starts a session or Game Boost (for apps like Wallpaper Engine).</summary>
    public bool SelectedIsDetected
    {
        get => _selected is not null && !_selected.IsIgnored;
        set
        {
            if (_selected is null || _syncing)
            {
                return;
            }

            var config = _config.Current;
            config.IgnoredGameIds.RemoveAll(id => string.Equals(id, _selected.Id, StringComparison.OrdinalIgnoreCase));
            if (!value)
            {
                config.IgnoredGameIds.Add(_selected.Id);
            }

            _config.Save(config);
            _selected.IsIgnored = !value;
            OnPropertyChanged();
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool ShowBoostToggle => _selected is not null && !_config.Current.BoostAllGames;

    public bool SelectedIsBoosted
    {
        get => _selected?.IsBoostSelected == true;
        set
        {
            if (_selected is null || _syncing)
            {
                return;
            }

            var config = _config.Current;
            config.BoostGameIds.RemoveAll(id => string.Equals(id, _selected.Id, StringComparison.OrdinalIgnoreCase));
            if (value)
            {
                config.BoostGameIds.Add(_selected.Id);
            }

            _config.Save(config);
            _selected.IsBoostSelected = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Called when the tab opens: scans once, then keeps in step with the boost service.</summary>
    public void OnShown()
    {
        if (!_boost.HasScanned && !_boost.IsScanning)
        {
            _ = _boost.RescanAsync();
        }

        Sync();
    }

    public void OnHidden()
    {
        _sizes?.Cancel();
    }

    /// <summary>Rebuilds the tiles from the boost service's library, keeping the selection.</summary>
    internal void Sync()
    {
        _syncing = true;
        var before = _all.Select(g => g.Id).ToList();
        var program = _selected?.Game.ExecutablePath;
        try
        {
            var config = _config.Current;
            var ignored = config.IgnoredGameIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var boosted = config.BoostGameIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var byId = _all.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
            _all.Clear();
            foreach (var game in _boost.Games)
            {
                if (byId.TryGetValue(game.Id, out var existing))
                {
                    if (existing.Game != game)
                    {
                        var knownSize = existing.SizeBytes;
                        existing.Game = game;
                        existing.SizeBytes = game.SizeBytes ?? knownSize;
                    }
                }
                else
                {
                    existing = new GameItemViewModel(game);
                    _ = LoadIconAsync(existing);
                    _ = LoadCoverAsync(existing);
                }

                existing.IsIgnored = ignored.Contains(game.Id);
                existing.IsBoostSelected = boosted.Contains(game.Id);
                existing.IsRunning = _boost.ActiveGame?.Id == game.Id;
                _all.Add(existing);
            }

            BuildLauncherChips();
            ApplyFilter();
            if (_selected is not null && !_all.Contains(_selected))
            {
                SelectedGame = null;
            }

            OnPropertyChanged(nameof(IsScanning));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(GameCount));
            OnPropertyChanged(nameof(ShowBoostToggle));
            OnPropertyChanged(nameof(SelectedIsBoosted));
            OnPropertyChanged(nameof(SelectedIsDetected));
            RescanCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            _syncing = false;
        }

        if (_selected is not null && !string.Equals(program, _selected.Game.ExecutablePath, StringComparison.OrdinalIgnoreCase))
        {
            // Another program was chosen for this game: its own Windows settings are shown from now on.
            LoadSelectedSettings();
            OnPropertyChanged(nameof(PriorityNote));
            NotifyCommands();
        }

        if (!_all.Select(g => g.Id).SequenceEqual(before))
        {
            LibraryChanged?.Invoke(this, EventArgs.Empty);
        }

        if (!_boost.IsScanning && _all.Any(g => g.SizeBytes is null && !_measured.Contains(g.Id)))
        {
            StartSizeScan();
        }
    }

    private void BuildLauncherChips()
    {
        Launchers.Clear();
        Launchers.Add(new DriverClassFilter(AllLaunchers, _all.Count, f => LauncherFilter = f.Name) { IsSelected = _launcherFilter == AllLaunchers });
        foreach (var group in _all.GroupBy(g => g.LauncherName).OrderByDescending(g => g.Count()))
        {
            Launchers.Add(new DriverClassFilter(group.Key, group.Count(), f => LauncherFilter = f.Name) { IsSelected = _launcherFilter == group.Key });
        }

        if (Launchers.All(l => !l.IsSelected))
        {
            _launcherFilter = AllLaunchers;
            Launchers[0].IsSelected = true;
        }
    }

    private void ApplyFilter()
    {
        var search = _searchText.Trim();
        var launcher = _launcherFilter == AllLaunchers ? null : _launcherFilter;
        var visible = _all.Where(g => g.Matches(search, launcher)).ToList();
        // Only the differences are applied, so the chosen game stays chosen and the list does not jump.
        for (var i = Games.Count - 1; i >= 0; i--)
        {
            if (!visible.Contains(Games[i]))
            {
                Games.RemoveAt(i);
            }
        }

        for (var i = 0; i < visible.Count; i++)
        {
            var at = Games.IndexOf(visible[i]);
            if (at < 0)
            {
                Games.Insert(i, visible[i]);
            }
            else if (at != i)
            {
                Games.Move(at, i);
            }
        }
    }

    private async Task LoadCoverAsync(GameItemViewModel item)
    {
        if (_footage is not null && !item.HasArt && !item.IsIgnored)
        {
            item.Cover = (await _footage.PicturesAsync(item.Game)).Cover;
        }
    }

    private static async Task LoadIconAsync(GameItemViewModel item)
    {
        if (item.HasArt || item.Game.ExecutablePath is not { } exe)
        {
            return;
        }

        item.Icon = await Task.Run(() => ExecutableIcons.Get(exe));
    }

    /// <summary>Works out missing game sizes in the background, one game at a time, without blocking anything.</summary>
    private void StartSizeScan()
    {
        if (_sizes is { IsCancellationRequested: false })
        {
            return;
        }

        var current = new CancellationTokenSource();
        _sizes = current;
        var token = current.Token;
        var pending = _all.Where(g => g.SizeBytes is null && !_measured.Contains(g.Id)).ToList();
        _ = Task.Run(async () =>
        {
            foreach (var item in pending)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                var size = FolderSize(item.Game.InstallPath, token);
                if (token.IsCancellationRequested || System.Windows.Application.Current is not { } app)
                {
                    break;
                }

                await app.Dispatcher.InvokeAsync(() =>
                {
                    // Also when it could not be measured in time, so a huge folder is not read again and again.
                    _measured.Add(item.Id);
                    if (size is { } bytes)
                    {
                        item.SizeBytes = bytes;
                        OnPropertyChanged(nameof(Summary));
                    }
                });
            }
        }, token).ContinueWith(_ => Interlocked.CompareExchange(ref _sizes, null, current), TaskScheduler.Default);
    }

    internal static long? FolderSize(string folder, CancellationToken token)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var watch = Stopwatch.StartNew();
        long total = 0;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                if (token.IsCancellationRequested || watch.Elapsed > TimeSpan.FromSeconds(20))
                {
                    return null;
                }

                total += file.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return total;
    }

    // ------------------------------------------------------------------ Actions

    private void Launch(GameItemViewModel? item)
    {
        var game = (item ?? _selected)?.Game;
        if (game is null)
        {
            return;
        }

        var result = game.LaunchUri is { } uri ? _launcher.OpenGameLink(uri)
            : game.ExecutablePath is { } exe ? _launcher.StartProgram(exe)
            : null;
        LaunchFailed = result?.Succeeded != true;
        Report(Demo.DemoMode.IsOn ? "This is the demo, so no game was started."
            : result?.Message ?? "avgstef does not know how to start this game. Open it from its launcher.");
    }

    private async Task AddGameAsync()
    {
        var exe = _files.PickFile("Choose the game's program", "Programs (*.exe)|*.exe");
        if (exe is null)
        {
            return;
        }

        var config = _config.Current;
        if (config.CustomGames.Any(c => string.Equals(c.ExecutablePath, exe, StringComparison.OrdinalIgnoreCase)))
        {
            Report("That game is already in your library.");
            return;
        }

        string name;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            name = !string.IsNullOrWhiteSpace(info.ProductName) && info.ProductName.Length <= 80 ? info.ProductName.Trim() : Path.GetFileNameWithoutExtension(exe);
        }
        catch (FileNotFoundException)
        {
            name = Path.GetFileNameWithoutExtension(exe);
        }

        config.CustomGames.Add(new CustomGame { Name = name, ExecutablePath = exe });
        if (!_config.Save(config))
        {
            Report("The game could not be saved to your library.");
            return;
        }

        SearchText = string.Empty;
        LauncherFilter = AllLaunchers;
        await _boost.RescanAsync();
        SelectedGame = _all.FirstOrDefault(g => g.IsCustom && string.Equals(g.Game.ExecutablePath, exe, StringComparison.OrdinalIgnoreCase));
        Report($"{name} was added to your library.");
    }

    private async Task RemoveCustomAsync()
    {
        if (_selected is not { IsCustom: true } item)
        {
            return;
        }

        if (!await _confirm.ConfirmAsync($"Remove {item.Name} from the library?", "Only avgstef's entry is removed; the game itself stays installed.", "Remove"))
        {
            return;
        }

        var config = _config.Current;
        config.CustomGames.RemoveAll(c => string.Equals(c.ExecutablePath, item.Game.ExecutablePath, StringComparison.OrdinalIgnoreCase));
        _config.Save(config);
        SelectedGame = null;
        await _boost.RescanAsync();
    }

    private void ChangeExecutable()
    {
        if (_selected is null)
        {
            return;
        }

        var exe = _files.PickFile($"Choose the program that runs {_selected.Name}", "Programs (*.exe)|*.exe");
        if (exe is null)
        {
            return;
        }

        var config = _config.Current;
        if (_selected.IsCustom)
        {
            var entry = config.CustomGames.FirstOrDefault(c => string.Equals(c.ExecutablePath, _selected.Game.ExecutablePath, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                entry.ExecutablePath = exe;
            }
        }
        else
        {
            config.ExecutableOverrides[_selected.Id] = exe;
        }

        _config.Save(config);
        if (_selected.IsCustom)
        {
            _ = _boost.RescanAsync();
        }

        Report($"avgstef now uses {Path.GetFileName(exe)} for {_selected.Name}.");
    }

    private void LoadSelectedSettings()
    {
        _savedSettings = _selected?.Game.ExecutablePath is { } exe ? _settings.Read(exe) : GameSettings.Default;
        _editGpu = GpuChoices.First(c => c.Value == _savedSettings.Gpu);
        _editFullscreen = _savedSettings.DisableFullscreenOptimizations;
        _editDpi = DpiChoices.First(c => c.Value == _savedSettings.Dpi);
        _editPriority = PriorityChoices.First(c => c.Value == _savedSettings.Priority);
        OnPropertyChanged(nameof(EditGpu));
        OnPropertyChanged(nameof(EditFullscreenOptimizationsOff));
        OnPropertyChanged(nameof(EditDpi));
        OnPropertyChanged(nameof(EditPriority));
        OnPropertyChanged(nameof(IsSettingsDirty));
        Message = null;
    }

    private GameSettings CurrentEdit() => new(_editGpu.Value, _editFullscreen, _editDpi.Value, _editPriority.Value);

    private void OnEdited()
    {
        OnPropertyChanged(nameof(IsSettingsDirty));
        NotifyCommands();
    }

    private void SaveSettings()
    {
        if (_selected?.Game.ExecutablePath is not { } exe)
        {
            return;
        }

        var result = _settings.Write(exe, CurrentEdit());
        Report(result.Message);
        LoadSelectedSettings();
        Message = result.Message;
        NotifyCommands();
    }

    private void ResetSettings()
    {
        if (_selected?.Game.ExecutablePath is not { } exe)
        {
            return;
        }

        var result = _settings.Write(exe, GameSettings.Default);
        LoadSelectedSettings();
        Message = result.Succeeded ? "Back to Windows' defaults: avgstef's entries for this game were removed." : result.Message;
        NotifyCommands();
    }

    private void Report(string message)
    {
        Message = message;
        _logger.LogInformation("Game library: {Message}", message);
    }

    private void NotifyCommands()
    {
        OpenFolderCommand.NotifyCanExecuteChanged();
        OpenStoreCommand.NotifyCanExecuteChanged();
        SaveSettingsCommand.NotifyCanExecuteChanged();
        ResetSettingsCommand.NotifyCanExecuteChanged();
        ChangeExecutableCommand.NotifyCanExecuteChanged();
        RemoveCustomCommand.NotifyCanExecuteChanged();
    }
}
