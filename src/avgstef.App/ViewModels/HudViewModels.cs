using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Hud;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>An on/off choice bound to a switch.</summary>
public sealed class SwitchItem(string id, string name, string? description, Func<bool> read, Action<bool> write) : ObservableObject
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string? Description { get; } = description;

    public bool IsOn
    {
        get => read();
        set
        {
            if (read() != value)
            {
                write(value);
                OnPropertyChanged();
            }
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsOn));
}

/// <summary>One shortcut that can be changed.</summary>
public sealed class ShortcutRow(HotkeyAction action, HudConfigStore config, ShortcutCenter center) : ObservableObject
{
    public string Name { get; } = action switch
    {
        HotkeyAction.Overlay => "Overlay on or off",
        HotkeyAction.Crosshair => "Crosshair on or off",
        HotkeyAction.Boost => "Game Boost on or off",
        HotkeyAction.NextProfile => "Next performance profile",
        HotkeyAction.FrameTest => "Start or finish an FPS test",
        _ => "Open avgstef",
    };

    public string Shortcut
    {
        get => config.Current.Shortcuts.GetValueOrDefault(action, string.Empty);
        set
        {
            if (value != Shortcut)
            {
                config.Update(c =>
                {
                    // The shortcut moves here when another action had it.
                    foreach (var other in c.Shortcuts.Where(s => s.Value == value).Select(s => s.Key).ToList())
                    {
                        c.Shortcuts[other] = string.Empty;
                    }

                    c.Shortcuts[action] = value ?? string.Empty;
                });
            }

            Refresh();
        }
    }

    public string Note => center.Works(action) ? string.Empty : "Another program uses these keys";

    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>The Overlay page: a live preview and every choice about the overlay. Changes apply at once.</summary>
public sealed class OverlayViewModel : ObservableObject, IPageLifecycle, IPageWithSections
{
    private static readonly string[] Sections = ["numbers", "crosshair", "shortcuts"];

    private readonly HudConfigStore _config;
    private readonly OverlayService _overlay;
    private readonly MetricsHub _hub;
    private readonly FrameService _frames;
    private IDisposable? _readings;
    private IDisposable? _counting;
    private int _tab;

    public OverlayViewModel(HudConfigStore config, OverlayService overlay, MetricsHub hub, FootageService footage, ShortcutCenter shortcuts, FrameService frames)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        Footage = footage ?? throw new ArgumentNullException(nameof(footage));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        Metrics = Enum.GetValues<OverlayMetric>().Select(m => new SwitchItem(m.ToString(), OverlayItem.NameOf(m), null,
            () => _config.Current.Overlay.Metrics.Contains(m),
            on => _config.Update(c =>
            {
                c.Overlay.Metrics.Remove(m);
                if (on)
                {
                    c.Overlay.Metrics.Add(m);
                    c.Overlay.Metrics.Sort();
                }
            }))).ToList();
        ColorCommand = new RelayCommand<string>(color => CrosshairColor = color ?? CrosshairColor);
        Shortcuts = Hotkeys.Defaults.Keys.Select(action => new ShortcutRow(action, _config, shortcuts)).ToList();
        _config.Changed += (_, _) => OnPropertyChanged(string.Empty);
        shortcuts.Changed += (_, _) =>
        {
            foreach (var row in Shortcuts)
            {
                row.Refresh();
            }
        };
        Views.ShortcutBox.ListeningChanged += (_, listening) => shortcuts.Pause(listening);
    }

    public OverlayData Data => _overlay.Data;

    /// <summary>Real footage behind the preview.</summary>
    public FootageService Footage { get; }

    public IReadOnlyList<SwitchItem> Metrics { get; }

    public IReadOnlyList<string> Styles { get; } = ["Line", "Panel", "Bars"];

    public IReadOnlyList<string> Corners { get; } = ["Top left", "Top right", "Bottom left", "Bottom right"];

    public bool IsEnabled { get => _config.Current.Overlay.Enabled; set => Change(IsEnabled != value, c => c.Overlay.Enabled = value); }

    public bool OnlyInGames { get => _config.Current.Overlay.OnlyInGames; set => Change(OnlyInGames != value, c => c.Overlay.OnlyInGames = value); }

    public int StyleIndex { get => (int)_config.Current.Overlay.Style; set => Change(StyleIndex != value, c => c.Overlay.Style = (OverlayStyle)value); }

    public int CornerIndex { get => (int)_config.Current.Overlay.Corner; set => Change(CornerIndex != value, c => c.Overlay.Corner = (OverlayCorner)value); }

    public int Strength { get => _config.Current.Overlay.Strength; set => Change(Strength != value, c => c.Overlay.Strength = value); }

    public double PreviewOpacity => Strength / 100.0;

    public string HotkeyNote => Shortcuts[0].Shortcut is { Length: > 0 } keys ? keys.Replace("+", " + ", StringComparison.Ordinal) : "None";

    // ------------------------------------------------------------------ tabs

    public string? CurrentSection => Sections[_tab];

    public void ShowSection(string sectionId)
    {
        var index = Array.IndexOf(Sections, sectionId);
        Tab = index < 0 ? _tab : index;
    }

    public int Tab
    {
        get => _tab;
        set
        {
            if (SetProperty(ref _tab, value))
            {
                OnPropertyChanged(nameof(IsNumbers));
                OnPropertyChanged(nameof(IsCrosshair));
                OnPropertyChanged(nameof(IsShortcuts));
            }
        }
    }

    public bool IsNumbers => _tab == 0;

    public bool IsCrosshair => _tab == 1;

    public bool IsShortcuts => _tab == 2;

    public IReadOnlyList<ShortcutRow> Shortcuts { get; }

    // ------------------------------------------------------------------ crosshair

    public CrosshairConfig Crosshair => _config.Current.Crosshair;

    public IReadOnlyList<string> Shapes { get; } = ["Cross", "Dot", "Circle", "T"];

    public IReadOnlyList<string> CrosshairColors { get; } = ["#00FF7F", "#00E5FF", "#FF3B3B", "#FFE600", "#FF4FD8", "#FFFFFF"];

    public bool CrosshairOn { get => Crosshair.Enabled; set => Change(CrosshairOn != value, c => c.Crosshair.Enabled = value); }

    public bool CrosshairOnlyInGames { get => Crosshair.OnlyInGames; set => Change(CrosshairOnlyInGames != value, c => c.Crosshair.OnlyInGames = value); }

    public int ShapeIndex { get => (int)Crosshair.Shape; set => Change(ShapeIndex != value, c => c.Crosshair.Shape = (CrosshairShape)value); }

    public int CrosshairSize { get => Crosshair.Size; set => Change(CrosshairSize != value, c => c.Crosshair.Size = value); }

    public int CrosshairGap { get => Crosshair.Gap; set => Change(CrosshairGap != value, c => c.Crosshair.Gap = value); }

    public int CrosshairThickness { get => Crosshair.Thickness; set => Change(CrosshairThickness != value, c => c.Crosshair.Thickness = value); }

    public int CrosshairOpacity { get => Crosshair.Opacity; set => Change(CrosshairOpacity != value, c => c.Crosshair.Opacity = value); }

    public bool CrosshairDot { get => Crosshair.CenterDot; set => Change(CrosshairDot != value, c => c.Crosshair.CenterDot = value); }

    public bool CrosshairOutline { get => Crosshair.Outline; set => Change(CrosshairOutline != value, c => c.Crosshair.Outline = value); }

    public string CrosshairColor { get => Crosshair.Color; set => Change(CrosshairColor != value, c => c.Crosshair.Color = value); }

    public bool HasGap => Crosshair.Shape != CrosshairShape.Dot;

    public bool HasThickness => Crosshair.Shape != CrosshairShape.Dot;

    public IRelayCommand<string> ColorCommand { get; }

    /// <summary>Why FPS cannot be shown, or null.</summary>
    public string? FrameProblem => _frames.Problem;

    public void OnNavigatedTo()
    {
        _readings ??= _hub.Use(inBackground: false, ping: true);
        _counting ??= _frames.Use();
        OnPropertyChanged(nameof(FrameProblem));
    }

    public void OnNavigatedFrom()
    {
        _counting?.Dispose();
        _counting = null;
        _readings?.Dispose();
        _readings = null;
    }

    private void Change(bool differs, Action<HudConfig> change)
    {
        if (differs)
        {
            _config.Update(change);
        }
    }
}

/// <summary>A widget on the Widgets page: a live preview and a switch that puts it on the desktop.</summary>
public sealed class WidgetChoice(string id, WidgetData data, SwitchItem toggle, int order)
{
    public string Id { get; } = id;

    public WidgetData Data { get; } = data;

    public SwitchItem Switch { get; } = toggle;

    public double Width { get; } = WidgetService.WidthOf(id);

    public string TemplateKey { get; } = "Widget." + id;

    public int EntranceDelay { get; } = 60 + (order * 70);
}

public sealed class WidgetsViewModel : ObservableObject, IPageLifecycle
{
    private readonly HudConfigStore _config;
    private readonly WidgetService _widgets;
    private readonly MetricsHub _hub;
    private IDisposable? _readings;

    public WidgetsViewModel(HudConfigStore config, WidgetService widgets, MetricsHub hub)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _widgets = widgets ?? throw new ArgumentNullException(nameof(widgets));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        Widgets = WidgetIds.All.Select((id, i) => new WidgetChoice(id, widgets.Data, new SwitchItem(id, Name(id), Describe(id),
            () => _config.Current.Widget(id).Enabled, on => _config.Update(c => Turn(c, id, on))), i)).ToList();
        Lock = new SwitchItem("lock", "Lock positions", null, () => _config.Current.LockWidgets, on => _config.Update(c => c.LockWidgets = on));
        HideInGame = new SwitchItem("hide", "Hide while a game runs", null, () => _config.Current.HideWidgetsInGame, on => _config.Update(c => c.HideWidgetsInGame = on));
        Tray = new SwitchItem("tray", "Keep running when I close the window", null, () => _config.Current.KeepInTray, on => _config.Update(c => c.KeepInTray = on));
        _config.Changed += (_, _) =>
        {
            foreach (var widget in Widgets)
            {
                widget.Switch.Refresh();
            }

            OnPropertyChanged(nameof(Summary));
        };
    }

    /// <summary>A widget that was never used starts on the right side of the desktop, away from the icons.</summary>
    private static void Turn(HudConfig config, string id, bool on)
    {
        const double blockWidth = 1068;
        var isNew = !config.Widgets.ContainsKey(id);
        var widget = config.Widget(id);
        widget.Enabled = on;
        if (isNew)
        {
            widget.Left += Math.Max(0, Math.Floor((System.Windows.SystemParameters.WorkArea.Width - blockWidth) / WidgetGrid.StepX)) * WidgetGrid.StepX;
        }
    }

    public IReadOnlyList<WidgetChoice> Widgets { get; }

    public SwitchItem Lock { get; }

    public SwitchItem HideInGame { get; }

    public SwitchItem Tray { get; }

    public string Summary
    {
        get
        {
            var config = _config.Current;
            return WidgetIds.All.Count(id => config.Widget(id).Enabled) switch
            {
                0 => "Nothing on your desktop yet.",
                1 => "1 widget on your desktop.",
                var count => $"{count} widgets on your desktop.",
            };
        }
    }

    public void OnNavigatedTo()
    {
        _readings ??= _hub.Use(inBackground: false, ping: true);
        _widgets.Data.RefreshDrives();
    }

    public void OnNavigatedFrom()
    {
        _readings?.Dispose();
        _readings = null;
    }

    private static string Name(string id) => id switch
    {
        WidgetIds.Pc => "This PC",
        WidgetIds.Play => "Continue playing",
        WidgetIds.Week => "Playtime",
        WidgetIds.Boost => "Game Boost",
        WidgetIds.Ping => "Ping",
        _ => "Storage",
    };

    private static string Describe(string id) => id switch
    {
        WidgetIds.Pc => "Processor, graphics, memory",
        WidgetIds.Play => "Your last game, one click",
        WidgetIds.Week => "Hours per day, last 7 days",
        WidgetIds.Boost => "On and off switch",
        WidgetIds.Ping => "Delay to the internet",
        _ => "Free space per drive",
    };
}
