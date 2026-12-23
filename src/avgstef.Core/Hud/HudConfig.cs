namespace avgstef.Core.Hud;

public enum OverlayStyle
{
    Line,
    Panel,
    Bars,
}

public enum OverlayCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>Figures the overlay can show. Stored by name, so the order here can change.</summary>
public enum OverlayMetric
{
    Frames,
    Lows,
    GraphicsLoad,
    GraphicsTemperature,
    ProcessorLoad,
    Memory,
    Ping,
    SessionTime,
    Clock,
}

public sealed class OverlayConfig
{
    public const int MinStrength = 40;

    public bool Enabled { get; set; }

    /// <summary>Show the overlay only while a game from the library runs.</summary>
    public bool OnlyInGames { get; set; }

    public OverlayStyle Style { get; set; } = OverlayStyle.Line;

    public OverlayCorner Corner { get; set; } = OverlayCorner.TopLeft;

    /// <summary>Opacity in percent (40–100).</summary>
    public int Strength { get; set; } = 92;

    public List<OverlayMetric> Metrics { get; set; } =
        [OverlayMetric.GraphicsLoad, OverlayMetric.GraphicsTemperature, OverlayMetric.ProcessorLoad, OverlayMetric.Memory];
}

/// <summary>Where one desktop widget sits. Positions are device-independent pixels on the desktop.</summary>
public sealed class WidgetPlacement
{
    public bool Enabled { get; set; }

    public double Left { get; set; }

    public double Top { get; set; }
}

public static class WidgetIds
{
    public const string Pc = "pc";
    public const string Play = "play";
    public const string Week = "week";
    public const string Boost = "boost";
    public const string Ping = "ping";
    public const string Storage = "storage";

    public static IReadOnlyList<string> All { get; } = [Pc, Play, Week, Boost, Ping, Storage];
}

/// <summary>Overlay and widget choices, saved in hud.json next to the settings.</summary>
public sealed class HudConfig
{
    public OverlayConfig Overlay { get; set; } = new();

    public CrosshairConfig Crosshair { get; set; } = new();

    /// <summary>Shortcuts as text, by action.</summary>
    public Dictionary<HotkeyAction, string> Shortcuts { get; set; } = new(Hotkeys.Defaults);

    public Dictionary<string, WidgetPlacement> Widgets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool LockWidgets { get; set; }

    public bool HideWidgetsInGame { get; set; } = true;

    /// <summary>Closing the window keeps avgstef in the notification area while the overlay or a widget is on.</summary>
    public bool KeepInTray { get; set; } = true;

    public bool NeedsBackground => KeepInTray && (Overlay.Enabled || Crosshair.Enabled || Widgets.Values.Any(w => w.Enabled));

    /// <summary>Default places: a tidy block in the top left corner of the desktop.</summary>
    public static (double Left, double Top) DefaultPlace(string id) => id switch
    {
        WidgetIds.Pc => (40, 40),
        WidgetIds.Play => (524, 40),
        WidgetIds.Week => (40, 252),
        WidgetIds.Boost => (524, 252),
        WidgetIds.Ping => (768, 252),
        _ => (40, 464),
    };

    public WidgetPlacement Widget(string id)
    {
        if (!Widgets.TryGetValue(id, out var placement))
        {
            var (left, top) = DefaultPlace(id);
            placement = new WidgetPlacement { Left = left, Top = top };
            Widgets[id] = placement;
        }

        return placement;
    }

    /// <summary>Repairs values from a hand-edited or damaged file instead of trusting them.</summary>
    public void Normalize()
    {
        Overlay ??= new OverlayConfig();
        if (!Enum.IsDefined(Overlay.Style))
        {
            Overlay.Style = OverlayStyle.Line;
        }

        if (!Enum.IsDefined(Overlay.Corner))
        {
            Overlay.Corner = OverlayCorner.TopLeft;
        }

        Overlay.Strength = Math.Clamp(Overlay.Strength, OverlayConfig.MinStrength, 100);
        Overlay.Metrics = (Overlay.Metrics ?? []).Where(m => Enum.IsDefined(m)).Distinct().ToList();
        Crosshair ??= new CrosshairConfig();
        Crosshair.Normalize();
        var shortcuts = new Dictionary<HotkeyAction, string>();
        foreach (var (action, standard) in Hotkeys.Defaults)
        {
            var wanted = Shortcuts is not null && Shortcuts.TryGetValue(action, out var chosen) ? Hotkeys.Clean(chosen) ?? standard : standard;
            shortcuts[action] = wanted.Length > 0 && shortcuts.ContainsValue(wanted) ? string.Empty : wanted;
        }

        Shortcuts = shortcuts;
        var known = new Dictionary<string, WidgetPlacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, placement) in Widgets ?? [])
        {
            if (placement is null || !WidgetIds.All.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!double.IsFinite(placement.Left) || !double.IsFinite(placement.Top))
            {
                (placement.Left, placement.Top) = DefaultPlace(id);
            }

            known[id] = placement;
        }

        Widgets = known;
    }

    public HudConfig Clone() => new()
    {
        Overlay = new OverlayConfig
        {
            Enabled = Overlay.Enabled,
            OnlyInGames = Overlay.OnlyInGames,
            Style = Overlay.Style,
            Corner = Overlay.Corner,
            Strength = Overlay.Strength,
            Metrics = [.. Overlay.Metrics],
        },
        Crosshair = Crosshair.Clone(),
        Shortcuts = new Dictionary<HotkeyAction, string>(Shortcuts),
        Widgets = Widgets.ToDictionary(p => p.Key, p => new WidgetPlacement { Enabled = p.Value.Enabled, Left = p.Value.Left, Top = p.Value.Top }, StringComparer.OrdinalIgnoreCase),
        LockWidgets = LockWidgets,
        HideWidgetsInGame = HideWidgetsInGame,
        KeepInTray = KeepInTray,
    };
}

/// <summary>Snaps dragged widgets to a grid, so several of them line up without effort.</summary>
public static class WidgetGrid
{
    public const double Origin = 40;
    public const double StepX = 122;
    public const double StepY = 106;

    public static (double Left, double Top) Snap(double left, double top)
        => (Origin + (Math.Round((left - Origin) / StepX) * StepX), Origin + (Math.Round((top - Origin) / StepY) * StepY));
}
