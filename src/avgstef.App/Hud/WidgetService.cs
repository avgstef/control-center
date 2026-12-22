using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Formatting;
using avgstef.Core.Gaming;
using avgstef.Core.Hud;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using avgstef.Resources.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.Hud;

public sealed record WidgetDay(string Label, double Height, string ToolTip);

public sealed record WidgetDrive(string Name, string FreeText, double UsedPercent, bool IsLow);

/// <summary>Live content of every widget. The desktop widgets and their previews on the Widgets page share it.</summary>
public sealed class WidgetData : ObservableObject
{
    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _gaming;
    private readonly GameSessionStore _sessions;
    private readonly ISystemInfoProvider _system;
    private readonly GameLibraryViewModel _library;
    private readonly TimeProvider _time;
    private MetricsSnapshot _now = MetricsSnapshot.Empty;
    private GameItemViewModel? _lastGame;
    private readonly FootageService _footage;
    private string? _picture;

    public WidgetData(GameBoostService boost, GamingConfigStore gaming, GameSessionStore sessions, ISystemInfoProvider system, GameLibraryViewModel library, TimeProvider time, FootageService footage)
    {
        _footage = footage;
        _boost = boost;
        _gaming = gaming;
        _sessions = sessions;
        _system = system;
        _library = library;
        _time = time;
        PlayCommand = new RelayCommand(() => _library.LaunchCommand.Execute(_lastGame), () => _lastGame is not null);
        _gaming.Changed += (_, _) => { OnPropertyChanged(nameof(BoostOn)); OnPropertyChanged(nameof(BoostText)); };
        _boost.StateChanged += (_, _) => { OnPropertyChanged(nameof(BoostText)); RefreshGames(); };
        _sessions.Added += (_, _) => RefreshGames();
        _library.LibraryChanged += (_, _) => RefreshGames();
        RefreshGames();
        RefreshDrives();
    }

    public IRelayCommand PlayCommand { get; }

    /// <summary>The game played last, or the first one in the library.</summary>
    public GameItemViewModel? LastGame => _lastGame;

    public bool IsPlaying => _boost.IsGameRunning;

    /// <summary>A few words under the name in the sidebar.</summary>
    public string ShortNote => _boost.ActiveSince is { } since
        ? string.Create(CultureInfo.CurrentCulture, $"Playing {(int)(_time.GetLocalNow() - since).TotalHours}:{(_time.GetLocalNow() - since).Minutes:00}")
        : _lastGame is null ? string.Empty
        : GameNote.StartsWith("Last played ", StringComparison.Ordinal) && GameNote["Last played ".Length..].Split(',')[0] is { Length: > 1 } day ? char.ToUpperInvariant(day[0]) + day[1..]
        : _lastGame.LauncherName;

    public string PlayHint => _lastGame is null ? "No game yet" : $"Play {_lastGame.Name}";

    /// <summary>True once something was played in the last seven days.</summary>
    public bool HasWeek { get; private set; }

    /// <summary>Keeps the time of a running game up to date.</summary>
    public void Tick()
    {
        OnPropertyChanged(nameof(ShortNote));
        OnPropertyChanged(nameof(IsPlaying));
    }

    public ObservableCollection<WidgetDay> Days { get; } = [];

    public ObservableCollection<WidgetDrive> Drives { get; } = [];

    public double Cpu => (_now.Cpu ?? 0) / 100;

    public string CpuText => Percent(_now.Cpu);

    public double Gpu => (_now.Gpu ?? 0) / 100;

    public string GpuText => Percent(_now.Gpu);

    public double Memory => (_now.MemoryPercent ?? 0) / 100;

    public string MemoryText => Percent(_now.MemoryPercent);

    public double PingValue => _now.Ping ?? double.NaN;

    public string PingText => _now.Ping is { } ping ? ping.ToString("0", CultureInfo.CurrentCulture) : "–";

    public string GameName => _lastGame?.Name ?? "No game yet";

    public string GameNote { get; private set; } = string.Empty;

    /// <summary>A wide picture of the last game.</summary>
    public string? GamePicture { get => _picture; private set => SetProperty(ref _picture, value); }

    public string WeekText { get; private set; } = "0 h";

    public bool BoostOn
    {
        get => _gaming.Current.BoostEnabled;
        set
        {
            var config = _gaming.Current;
            if (config.BoostEnabled != value)
            {
                config.BoostEnabled = value;
                _gaming.Save(config);
            }
        }
    }

    public string BoostText => _boost.IsBoostActive ? $"Boosting {_boost.ActiveGame?.Name}" : BoostOn ? (_gaming.Current.BoostAllGames ? "On for every game" : "On for chosen games") : "Off";

    public void Update(MetricsSnapshot now)
    {
        _now = now;
        foreach (var name in new[] { nameof(Cpu), nameof(CpuText), nameof(Gpu), nameof(GpuText), nameof(Memory), nameof(MemoryText), nameof(PingValue), nameof(PingText) })
        {
            OnPropertyChanged(name);
        }
    }

    public void RefreshDrives()
    {
        Drives.Clear();
        foreach (var drive in _system.GetFixedDrives().OrderBy(d => d.RootPath, StringComparer.OrdinalIgnoreCase).Take(2))
        {
            var letter = drive.RootPath.TrimEnd('\\');
            Drives.Add(new WidgetDrive(string.IsNullOrWhiteSpace(drive.VolumeLabel) ? $"Drive {letter}" : $"{drive.VolumeLabel} ({letter})",
                $"{ByteFormatter.Format(drive.FreeBytes)} free", drive.UsagePercent, drive.FreePercent < 10));
        }
    }

    private void RefreshGames()
    {
        var reports = _sessions.All;
        var games = _library.AllGames;
        var last = reports.Select(r => (Report: r, Item: games.FirstOrDefault(g => string.Equals(g.Id, r.GameId, StringComparison.OrdinalIgnoreCase)))).FirstOrDefault(p => p.Item is not null);
        _lastGame = _boost.ActiveGame is { } active ? games.FirstOrDefault(g => g.Id == active.Id) : null;
        _lastGame ??= last.Item ?? games.FirstOrDefault(g => !g.IsIgnored);
        GameNote = _lastGame is null ? "Games you play show up here"
            : last.Item is null ? $"Ready to play from {_lastGame.LauncherName}"
            : PlayText.LastPlayed(last.Report, _time.GetLocalNow());
        _ = LoadPictureAsync(_lastGame);

        var today = _time.GetLocalNow().Date;
        var first = today.AddDays(-6);
        var minutes = Enumerable.Range(0, 7).Select(i => reports.Where(r => r.Started.LocalDateTime.Date == first.AddDays(i)).Sum(r => (r.Ended - r.Started).TotalMinutes)).ToList();
        var most = Math.Max(60, minutes.Max());
        Days.Clear();
        for (var i = 0; i < 7; i++)
        {
            var name = CultureInfo.InvariantCulture.DateTimeFormat.GetShortestDayName(first.AddDays(i).DayOfWeek);
            Days.Add(new WidgetDay(name, 4 + (minutes[i] / most * 100), GameBoostService.FormatDuration(TimeSpan.FromMinutes(minutes[i]))));
        }

        var total = minutes.Sum();
        WeekText = total >= 60 ? string.Create(CultureInfo.CurrentCulture, $"{total / 60:0} h") : string.Create(CultureInfo.CurrentCulture, $"{total:0} min");
        HasWeek = total > 0;
        OnPropertyChanged(nameof(HasWeek));
        OnPropertyChanged(nameof(LastGame));
        OnPropertyChanged(nameof(PlayHint));
        OnPropertyChanged(nameof(GameName));
        OnPropertyChanged(nameof(GameNote));
        OnPropertyChanged(nameof(WeekText));
        Tick();
        PlayCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadPictureAsync(GameItemViewModel? game)
    {
        var media = game is null ? null : await _footage.PicturesAsync(game.Game);
        if (ReferenceEquals(game, _lastGame))
        {
            GamePicture = media?.Hero ?? media?.Cover;
        }
    }

    private static string Percent(double? value) => value is { } v ? v.ToString("0", CultureInfo.CurrentCulture) + "%" : "–";
}

/// <summary>Puts the chosen widgets on the desktop, lets you drag them and remembers where they are.</summary>
public sealed class WidgetService : IDisposable
{
    /// <summary>Room around a widget for its glow.</summary>
    private const double Halo = 26;

    private readonly HudConfigStore _config;
    private readonly MetricsHub _hub;
    private readonly GameBoostService _boost;
    private readonly Dictionary<string, Window> _windows = new(StringComparer.OrdinalIgnoreCase);
    private IDisposable? _readings;

    public WidgetService(HudConfigStore config, MetricsHub hub, GameBoostService boost, WidgetData data)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        Data = data ?? throw new ArgumentNullException(nameof(data));
    }

    public WidgetData Data { get; }

    public static double WidthOf(string id) => id is WidgetIds.Boost or WidgetIds.Ping ? 220 : 464;

    public void Start()
    {
        _config.Changed += (_, _) => Apply();
        _boost.StateChanged += (_, _) => Apply();
        _hub.Updated += (_, _) => Data.Update(_hub.Latest);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Apply();
    }

    /// <summary>Brings widgets back onto the desktop after a screen was removed or its resolution changed.</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        foreach (var (id, window) in _windows)
        {
            Put(window, _config.Current.Widget(id));
        }
    });

    private static void Put(Window window, WidgetPlacement placement)
    {
        window.BeginAnimation(Window.LeftProperty, null);
        window.BeginAnimation(Window.TopProperty, null);
        window.Left = Math.Clamp(placement.Left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120) - Halo;
        window.Top = Math.Clamp(placement.Top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120) - Halo;
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        foreach (var window in _windows.Values)
        {
            window.Close();
        }

        _windows.Clear();
        _readings?.Dispose();
        _readings = null;
    }

    private void Apply()
    {
        var config = _config.Current;
        var hidden = config.HideWidgetsInGame && _boost.IsGameRunning;
        foreach (var id in WidgetIds.All)
        {
            var show = !hidden && config.Widget(id).Enabled;
            if (show && !_windows.ContainsKey(id))
            {
                _windows[id] = Open(id, config.Widget(id));
            }
            else if (!show && _windows.Remove(id, out var window))
            {
                Leave(window);
            }
        }

        var next = _windows.Count > 0 ? _hub.Use(inBackground: true, ping: _windows.ContainsKey(WidgetIds.Ping)) : null;
        _readings?.Dispose();
        _readings = next;
    }

    private Window Open(string id, WidgetPlacement placement)
    {
        var card = new ContentControl
        {
            Content = Data,
            ContentTemplate = (DataTemplate)Application.Current.FindResource("Widget." + id),
            Width = WidthOf(id),
            Height = 188,
            Margin = new Thickness(Halo),
            Focusable = false,
        };
        var window = HudWindows.Create(card, topmost: false);
        Put(window, placement);
        HudWindows.MakeToolWindow(window);
        window.Show();
        HudWindows.KeepAtBottom(window);
        new WidgetDrag(window, card, Halo, () => _config.Current.LockWidgets, (left, top) => _config.Update(c =>
        {
            c.Widget(id).Left = left;
            c.Widget(id).Top = top;
        }));
        if (MotionSettings.AnimationsEnabled)
        {
            window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }

        return window;
    }

    private static void Leave(Window window)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            window.Close();
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => window.Close();
        window.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

/// <summary>Moves a widget with the mouse and lets it line up with the grid when it is dropped.</summary>
internal sealed class WidgetDrag
{
    private readonly Window _window;
    private readonly FrameworkElement _card;
    private readonly double _halo;
    private readonly Func<bool> _isLocked;
    private readonly Action<double, double> _moved;
    private Point? _grip;

    public WidgetDrag(Window window, FrameworkElement card, double halo, Func<bool> isLocked, Action<double, double> moved)
    {
        (_window, _card, _halo, _isLocked, _moved) = (window, card, halo, isLocked, moved);
        card.PreviewMouseLeftButtonDown += OnDown;
        card.MouseMove += OnMove;
        card.MouseLeftButtonUp += (_, _) => Drop();
        card.LostMouseCapture += (_, _) => Drop();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_isLocked() || IsControl(e.OriginalSource as DependencyObject))
        {
            return;
        }

        WindowMotion.MoveTo(_window, _window.Left, _window.Top, false);
        _grip = e.GetPosition(_window);
        _card.CaptureMouse();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_grip is { } grip)
        {
            var at = e.GetPosition(_window);
            _window.Left += at.X - grip.X;
            _window.Top += at.Y - grip.Y;
        }
    }

    private void Drop()
    {
        if (_grip is null)
        {
            return;
        }

        _grip = null;
        _card.ReleaseMouseCapture();
        var (left, top) = WidgetGrid.Snap(_window.Left + _halo, _window.Top + _halo);
        WindowMotion.MoveTo(_window, left - _halo, top - _halo, true);
        _moved(left, top);
    }

    private static bool IsControl(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is ButtonBase)
            {
                return true;
            }

            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }
}
