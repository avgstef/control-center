using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using avgstef.Core.Configuration;
using avgstef.Resources.Controls;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.Services;

/// <summary>Appearance values that layout (not just colours) depends on; bound by the shell and the home hub.</summary>
public sealed class AppearanceState : ObservableObject
{
    private double _scale = 1;
    private bool _dockOnLeft;
    private bool _showHubConnectors = true;
    private double _glow = 1;
    private string _displayName = string.Empty;

    public double Scale { get => _scale; set => SetProperty(ref _scale, value); }

    public bool DockOnLeft
    {
        get => _dockOnLeft;
        set
        {
            if (SetProperty(ref _dockOnLeft, value))
            {
                OnPropertyChanged(nameof(DockAtBottom));
            }
        }
    }

    public bool DockAtBottom => !DockOnLeft;

    /// <summary>Strength of every light in the window: 0 off, 1 normal.</summary>
    public double Glow { get => _glow; set => SetProperty(ref _glow, value); }

    public bool ShowHubConnectors { get => _showHubConnectors; set => SetProperty(ref _showHubConnectors, value); }

    /// <summary>The user's chosen name, or empty to use the PC name.</summary>
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value ?? string.Empty); }
}

/// <summary>
/// Applies appearance settings by replacing application-level resources (accent, surfaces, corners, glow, pattern) and
/// updating <see cref="AppearanceState"/>. Controls reference these resources dynamically, so changes are instant.
/// </summary>
public sealed class ThemeService
{
    private readonly AppearanceState _state;

    public ThemeService(AppearanceState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
    }

    public static readonly IReadOnlyDictionary<AccentTheme, (Color Primary, Color Secondary, string Name)> Accents = new Dictionary<AccentTheme, (Color, Color, string)>
    {
        [AccentTheme.Orange] = (Rgb(0xFF7A1A), Rgb(0x19E3FF), "Neon orange"),
        [AccentTheme.Cyan] = (Rgb(0x19E3FF), Rgb(0x9B6BFF), "Electric cyan"),
        [AccentTheme.Violet] = (Rgb(0x9B6BFF), Rgb(0x19E3FF), "Violet"),
        [AccentTheme.Magenta] = (Rgb(0xFF3EA5), Rgb(0x19E3FF), "Magenta"),
        [AccentTheme.Lime] = (Rgb(0xA3FF3E), Rgb(0x2EE5C4), "Lime"),
        [AccentTheme.Gold] = (Rgb(0xFFC145), Rgb(0xFF7A1A), "Gold"),
        [AccentTheme.Ruby] = (Rgb(0xFF4D6A), Rgb(0x9B6BFF), "Ruby"),
        [AccentTheme.Ice] = (Rgb(0x8FD3FF), Rgb(0xB8A6FF), "Ice"),
    };

    private sealed record Palette(
        uint Background, uint Surface, uint Raised, uint Hover, uint Border, uint BorderStrong,
        uint CardTop, uint CardBottom, uint HeroTop, uint HeroMid, uint HeroBottom, uint NodeTop, uint NodeBottom, double AmbientBoost);

    private static readonly IReadOnlyDictionary<SurfaceStyle, Palette> Palettes = new Dictionary<SurfaceStyle, Palette>
    {
        [SurfaceStyle.Midnight] = new(0xFF060812, 0xFF0D111E, 0xFF131829, 0xFF1A2034, 0xFF1F2640, 0xFF2C3556, 0xE6121729, 0xE60B0F1B, 0xFF141A2E, 0xFF0B0F1C, 0xFF090C17, 0xFF1C2747, 0xFF0B1022, 1.0),
        [SurfaceStyle.Graphite] = new(0xFF0B0C0E, 0xFF131417, 0xFF1A1B1F, 0xFF222328, 0xFF2A2C33, 0xFF393C45, 0xE6181A1E, 0xE6111215, 0xFF1C1D22, 0xFF131417, 0xFF0E0F11, 0xFF2A2C33, 0xFF141518, 0.8),
        [SurfaceStyle.Oled] = new(0xFF000000, 0xFF08090B, 0xFF0F1013, 0xFF16171B, 0xFF1C1E24, 0xFF2A2D36, 0xF00B0C0E, 0xF0050506, 0xFF0D0E11, 0xFF060607, 0xFF000000, 0xFF1A1C22, 0xFF08090B, 0.6),
        [SurfaceStyle.Aurora] = new(0xFF080617, 0xFF100D24, 0xFF171333, 0xFF1F1A42, 0xFF282150, 0xFF3A3070, 0xE6151132, 0xE60D0A20, 0xFF1A1440, 0xFF100C26, 0xFF0A081A, 0xFF2A2058, 0xFF0F0B25, 1.8),
    };

    public static (Color Primary, Color Secondary) ResolveAccent(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Accent != AccentTheme.Custom && Accents.TryGetValue(settings.Accent, out var preset))
        {
            return (preset.Primary, preset.Secondary);
        }

        var primary = ParseHex(settings.CustomAccentColor) ?? Rgb(0xFF7A1A);
        return (primary, RotateHue(primary, 150));
    }

    public static string AccentName(AppSettings settings)
        => settings.Accent == AccentTheme.Custom ? $"Custom {settings.CustomAccentColor}" : Accents[settings.Accent].Name;

    public void Apply(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        MotionSettings.AnimationsEnabled = settings.EnableAnimations;
        MotionSettings.SpeedFactor = settings.AnimationSpeed switch
        {
            AnimationSpeed.Relaxed => 1.4,
            AnimationSpeed.Snappy => 0.65,
            _ => 1.0,
        };

        _state.Scale = Math.Clamp(settings.InterfaceScale, AppSettingsValidator.MinScale, AppSettingsValidator.MaxScale) / 100.0;
        _state.DockOnLeft = settings.DockPosition == DockPosition.Left;
        _state.ShowHubConnectors = settings.ShowHubConnectors;
        _state.Glow = Math.Min(GlowFactor(settings.Glow), 1.4);
        _state.DisplayName = settings.DisplayName;

        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        ApplyAccent(resources, settings);
        ApplySurfaces(resources, settings);
        ApplyCorners(resources, settings.Corners);
        ApplyFont(resources, settings.Font);
        resources["Brush.Pattern"] = CreatePattern(settings.BackgroundPattern, ResolveAccent(settings).Primary);
    }

    private static void ApplyAccent(ResourceDictionary resources, AppSettings settings)
    {
        var (primary, secondary) = ResolveAccent(settings);
        var glow = GlowFactor(settings.Glow);

        resources["Color.Accent"] = primary;
        resources["Brush.Accent"] = Frozen(new SolidColorBrush(primary));
        resources["Brush.AccentSecondary"] = Frozen(new SolidColorBrush(secondary));
        resources["Brush.AccentSoft"] = Frozen(new SolidColorBrush(WithAlpha(primary, 0x26)));
        resources["Brush.AccentBorderSoft"] = Frozen(new SolidColorBrush(WithAlpha(primary, 0x66)));
        resources["Brush.AccentGradient"] = Frozen(new LinearGradientBrush(primary, secondary, new Point(0, 0), new Point(1, 0)));
        resources["Brush.AccentFade"] = Frozen(new LinearGradientBrush(WithAlpha(primary, 0x55), WithAlpha(primary, 0x00), new Point(0, 0), new Point(0, 1)));
        resources["Brush.SecondaryFade"] = Frozen(new LinearGradientBrush(WithAlpha(secondary, 0x44), WithAlpha(secondary, 0x00), new Point(0, 0), new Point(0, 1)));
        resources["Brush.AmbientPrimary"] = Frozen(Radial(primary));
        resources["Brush.AmbientSecondary"] = Frozen(Radial(secondary));
        resources["Brush.TextOnAccent"] = Frozen(new SolidColorBrush(Luminance(primary) > 0.45 ? Color.FromRgb(0x0A, 0x0B, 0x0E) : Colors.White));

        var effect = new DropShadowEffect { Color = primary, BlurRadius = 16 * Math.Max(glow, 0.01), ShadowDepth = 0, Opacity = Math.Min(0.6 * glow, 0.9) };
        effect.Freeze();
        resources["Effect.AccentGlow"] = effect;
        resources["Effect.GoGlow"] = Frozen(new DropShadowEffect { Color = primary, BlurRadius = 40 * Math.Max(glow, 0.01), ShadowDepth = 0, Opacity = Math.Min(0.8 * glow, 1) });
        resources["Effect.DataGlow"] = Frozen(new DropShadowEffect { Color = Rgb(0x19E3FF), BlurRadius = 18 * Math.Max(glow, 0.01), ShadowDepth = 0, Opacity = Math.Min(0.6 * glow, 1) });

        // Glass design: luminous gradient edges and icon tiles in the accent colours.
        resources["Brush.GlassBorder"] = Frozen(Gradient(new Point(0, 0), new Point(1, 1),
            (WithAlpha(primary, 0x88), 0), (Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF), 0.45), (WithAlpha(secondary, 0x2A), 1)));
        resources["Brush.GlassBorderStrong"] = Frozen(Gradient(new Point(0, 0), new Point(1, 1),
            (primary, 0), (Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 0.5), (WithAlpha(secondary, 0xAA), 1)));
        resources["Brush.GlassTile"] = Frozen(Gradient(new Point(0, 0), new Point(1, 1), (WithAlpha(primary, 0x40), 0), (WithAlpha(secondary, 0x14), 1)));
        var cardGlow = new DropShadowEffect { Color = primary, BlurRadius = 26 * Math.Max(glow, 0.01), ShadowDepth = 0, Opacity = Math.Min(0.28 * glow, 0.6) };
        cardGlow.Freeze();
        resources["Effect.CardGlow"] = cardGlow;
    }

    private static void ApplySurfaces(ResourceDictionary resources, AppSettings settings)
    {
        var p = Palettes[settings.Surface];
        resources["Brush.Background"] = Solid(p.Background);
        resources["Brush.Sidebar"] = Solid(p.Background);
        resources["Brush.Surface"] = Solid(p.Surface);
        resources["Brush.SurfaceRaised"] = Solid(p.Raised);
        resources["Brush.SurfaceHover"] = Solid(p.Hover);
        resources["Brush.Border"] = Solid(p.Border);
        resources["Brush.BorderStrong"] = Solid(p.BorderStrong);
        resources["Brush.Card"] = Frozen(new LinearGradientBrush(Argb(p.CardTop), Argb(p.CardBottom), new Point(0, 0), new Point(0, 1)));
        // Glass panels: a lighter, slightly tinted top edge fading into the card colour.
        var top = Argb(p.CardTop);
        var sheen = Color.FromArgb(top.A, (byte)Math.Min(255, top.R + 10), (byte)Math.Min(255, top.G + 10), (byte)Math.Min(255, top.B + 16));
        resources["Brush.GlassFill"] = Frozen(Gradient(new Point(0, 0), new Point(0.4, 1), (sheen, 0), (top, 0.35), (Argb(p.CardBottom), 1)));
        var hero = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        hero.GradientStops.Add(new GradientStop(Argb(p.HeroTop), 0));
        hero.GradientStops.Add(new GradientStop(Argb(p.HeroMid), 0.65));
        hero.GradientStops.Add(new GradientStop(Argb(p.HeroBottom), 1));
        resources["Brush.Hero"] = Frozen(hero);
        var node = new RadialGradientBrush { GradientOrigin = new Point(0.35, 0.3) };
        node.GradientStops.Add(new GradientStop(Argb(p.NodeTop), 0));
        node.GradientStops.Add(new GradientStop(Argb(p.NodeBottom), 1));
        resources["Brush.NodeFill"] = Frozen(node);

        var glow = GlowFactor(settings.Glow) * p.AmbientBoost;
        resources["Ambient.Primary"] = Math.Min(0.09 * glow, 0.3);
        resources["Ambient.Secondary"] = Math.Min(0.08 * glow, 0.3);
    }

    private static LinearGradientBrush Gradient(Point start, Point end, params (Color Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops)
        {
            brush.GradientStops.Add(new GradientStop(color, offset));
        }

        return brush;
    }

    private static void ApplyCorners(ResourceDictionary resources, CornerStyle corners)
    {
        var (card, hero, control) = corners switch
        {
            CornerStyle.Sharp => (4.0, 6.0, 3.0),
            CornerStyle.Soft => (22.0, 28.0, 16.0),
            _ => (14.0, 18.0, 10.0),
        };
        resources["Radius.Card"] = new CornerRadius(card);
        resources["Radius.Hero"] = new CornerRadius(hero);
        resources["Radius.Control"] = new CornerRadius(control);
    }

    public const string SanFranciscoText = "SF Pro Text, SF Pro, SF Pro Display, Segoe UI Variable Text, Segoe UI";
    public const string SanFranciscoDisplay = "SF Pro Display, SF Pro, SF Pro Text, Segoe UI Variable Display, Segoe UI";
    public const string SegoeText = "Segoe UI Variable Text, Segoe UI";
    public const string SegoeDisplay = "Segoe UI Variable Display, Segoe UI";

    public const string BarlowText = "./Fonts/#Barlow, Segoe UI Variable Text, Segoe UI";
    public const string BarlowDisplay = "./Fonts/#Barlow Semi Condensed, Segoe UI Variable Display, Segoe UI";

    /// <summary>Where the fonts that ship with avgstef live; other names in the lists are looked up on the PC.</summary>
    private static readonly Uri FontBase = new("pack://application:,,,/avgstef.Resources;component/");

    private static bool? _sanFranciscoInstalled;

    /// <summary>True when an SF Pro family is installed on this PC (checked once).</summary>
    public static bool IsSanFranciscoInstalled
    {
        get
        {
            if (_sanFranciscoInstalled is null)
            {
                try
                {
                    _sanFranciscoInstalled = Fonts.SystemFontFamilies.Any(f => f.Source.StartsWith("SF Pro", StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.IO.IOException)
                {
                    _sanFranciscoInstalled = false;
                }
            }

            return _sanFranciscoInstalled.Value;
        }
    }

    /// <summary>WPF font lists fall back left to right. Auto is Barlow, which ships with avgstef.</summary>
    public static (string Text, string Display) ResolveFont(UiFont font) => font switch
    {
        UiFont.Segoe => (SegoeText, SegoeDisplay),
        UiFont.SanFrancisco => (SanFranciscoText, SanFranciscoDisplay),
        _ => (BarlowText, BarlowDisplay),
    };

    private static void ApplyFont(ResourceDictionary resources, UiFont font)
    {
        var (text, display) = ResolveFont(font);
        resources["Font.UI"] = new FontFamily(FontBase, text);
        resources["Font.Display"] = new FontFamily(FontBase, display);
    }

    private static Brush CreatePattern(BackgroundPattern pattern, Color accent)
    {
        if (pattern == BackgroundPattern.None)
        {
            return Brushes.Transparent;
        }

        var ink = new SolidColorBrush(WithAlpha(accent, 0x1A));
        ink.Freeze();
        Geometry geometry = pattern == BackgroundPattern.Dots
            ? new EllipseGeometry(new Point(12, 12), 1.1, 1.1)
            : new GeometryGroup { Children = { new LineGeometry(new Point(0, 0), new Point(32, 0)), new LineGeometry(new Point(0, 0), new Point(0, 32)) } };
        var drawing = new GeometryDrawing(
            pattern == BackgroundPattern.Dots ? ink : null,
            pattern == BackgroundPattern.Grid ? new Pen(ink, 1) : null,
            geometry);
        var size = pattern == BackgroundPattern.Dots ? 24 : 32;
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, size, size),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private static double GlowFactor(GlowLevel glow) => glow switch
    {
        GlowLevel.Off => 0,
        GlowLevel.Soft => 0.55,
        GlowLevel.Vivid => 1.6,
        _ => 1.0,
    };

    public static Color? ParseHex(string? hex)
    {
        if (!AppSettingsValidator.IsHexColor(hex))
        {
            return null;
        }

        var value = uint.Parse(hex![1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Rgb(value);
    }

    public static double Luminance(Color c) => ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255.0;

    public static Color RotateHue(Color color, double degrees)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = 0, s, l = (max + min) / 2;
        var d = max - min;
        if (d == 0)
        {
            s = 0;
        }
        else
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
            h *= 60;
        }

        h = (h + degrees) % 360;
        if (h < 0)
        {
            h += 360;
        }

        double Hue(double p, double q, double t)
        {
            t = t < 0 ? t + 1 : t > 1 ? t - 1 : t;
            return t < 1.0 / 6 ? p + ((q - p) * 6 * t) : t < 0.5 ? q : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6) : p;
        }

        if (s == 0)
        {
            return color;
        }

        var q2 = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p2 = (2 * l) - q2;
        var hk = h / 360;
        return Color.FromRgb(
            (byte)Math.Round(Hue(p2, q2, hk + (1.0 / 3)) * 255),
            (byte)Math.Round(Hue(p2, q2, hk) * 255),
            (byte)Math.Round(Hue(p2, q2, hk - (1.0 / 3)) * 255));
    }

    private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush Solid(uint argb) => Frozen(new SolidColorBrush(Argb(argb)));

    private static RadialGradientBrush Radial(Color color)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(color, 0));
        brush.GradientStops.Add(new GradientStop(WithAlpha(color, 0), 1));
        return brush;
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
