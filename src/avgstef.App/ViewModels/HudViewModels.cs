using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Configuration;
using avgstef.Core.Hud;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;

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

/// <summary>The Overlay page: a live preview and every choice about the overlay. Changes apply at once.</summary>
public sealed class OverlayViewModel : ObservableObject, IPageLifecycle
{
    private readonly HudConfigStore _config;
    private readonly OverlayService _overlay;
    private readonly MetricsHub _hub;
    private IDisposable? _readings;

    public OverlayViewModel(HudConfigStore config, OverlayService overlay, MetricsHub hub)
    {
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
        _config.Changed += (_, _) => OnPropertyChanged(string.Empty);
    }

    public OverlayData Data => _overlay.Data;

    public IReadOnlyList<SwitchItem> Metrics { get; }

    public IReadOnlyList<string> Styles { get; } = ["Line", "Panel", "Bars"];

    public IReadOnlyList<string> Corners { get; } = ["Top left", "Top right", "Bottom left", "Bottom right"];

    public bool IsEnabled { get => _config.Current.Overlay.Enabled; set => Change(IsEnabled != value, c => c.Overlay.Enabled = value); }

    public bool OnlyInGames { get => _config.Current.Overlay.OnlyInGames; set => Change(OnlyInGames != value, c => c.Overlay.OnlyInGames = value); }

    public int StyleIndex { get => (int)_config.Current.Overlay.Style; set => Change(StyleIndex != value, c => c.Overlay.Style = (OverlayStyle)value); }

    public int CornerIndex { get => (int)_config.Current.Overlay.Corner; set => Change(CornerIndex != value, c => c.Overlay.Corner = (OverlayCorner)value); }

    public int Strength { get => _config.Current.Overlay.Strength; set => Change(Strength != value, c => c.Overlay.Strength = value); }

    public double PreviewOpacity => Strength / 100.0;

    public string HotkeyNote => _overlay.HotkeyWorks ? "Alt + O" : "Alt + O is used by another program";

    public void OnNavigatedTo() => _readings ??= _hub.Use(inBackground: false, ping: true);

    public void OnNavigatedFrom()
    {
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

/// <summary>Glow and motion within reach from every page. The Settings page has the same choices and more.</summary>
public sealed class QuickLookViewModel : ObservableObject
{
    private readonly ISettingsService _settings;

    public QuickLookViewModel(ISettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _settings.SettingsChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public IReadOnlyList<string> GlowNames { get; } = ["Off", "Soft", "Normal", "Vivid"];

    public IReadOnlyList<string> MotionNames { get; } = ["Off", "Calm", "Normal", "Fast"];

    public int GlowIndex { get => (int)_settings.Current.Glow; set => Change(GlowIndex != value, s => s.Glow = (GlowLevel)value); }

    public int MotionIndex
    {
        get => _settings.Current.EnableAnimations ? (int)_settings.Current.AnimationSpeed + 1 : 0;
        set => Change(MotionIndex != value, s =>
        {
            s.EnableAnimations = value > 0;
            if (value > 0)
            {
                s.AnimationSpeed = (AnimationSpeed)(value - 1);
            }
        });
    }

    private void Change(bool differs, Action<AppSettings> change)
    {
        if (differs)
        {
            var copy = _settings.Current.Clone();
            change(copy);
            _ = _settings.SaveAsync(copy);
        }
    }
}
