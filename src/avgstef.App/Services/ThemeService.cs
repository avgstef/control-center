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
        [AccentTheme.Orange] = (Rgb(0xFF7A1A), Rgb(0x19E3FF), "Orange"),
        [AccentTheme.Cyan] = (Rgb(0x19E3FF), Rgb(0x9B6BFF), "Cyan"),
        [AccentTheme.Violet] = (Rgb(0x9B6BFF), Rgb(0x19E3FF), "Violet"),
        [AccentTheme.Magenta] = (Rgb(0xFF3EA5), Rgb(0x19E3FF), "Magenta"),
        [AccentTheme.Lime] = (Rgb(0xA3FF3E), Rgb(0x2EE5C4), "Lime"),
        [AccentTheme.Gold] = (Rgb(0xFFC145), Rgb(0xFF7A1A), "Gold"),
        [AccentTheme.Ruby] = (Rgb(0xFF4D6A), Rgb(0x9B6BFF), "Ruby"),
        [AccentTheme.Ice] = (Rgb(0x8FD3FF), Rgb(0xB8A6FF), "Ice"),
    };

    /// <param name="Rail">The sidebar behind its glass.</param>
    /// <param name="Page">The page itself.</param>
    /// <param name="Panel">A group of content.</param>
    /// <param name="Raised">Buttons, chosen rows, menus and dialogs.</param>
    /// <param name="Hover">What the mouse is on.</param>
    internal sealed record Palette(uint Rail, uint Page, uint Panel, uint Raised, uint Hover);

    internal static readonly IReadOnlyDictionary<SurfaceStyle, Palette> Palettes = new Dictionary<SurfaceStyle, Palette>
    {
        [SurfaceStyle.Midnight] = new(0xFF0A0E16, 0xFF0F141D, 0xFF18202C, 0xFF232D3C, 0xFF2D394B),
        [SurfaceStyle.Graphite] = new(0xFF110F0D, 0xFF171412, 0xFF221E1B, 0xFF2E2925, 0xFF3A342F),
        [SurfaceStyle.Oled] = new(0xFF000000, 0xFF000000, 0xFF141210, 0xFF211E1C, 0xFF2E2A27),
        [SurfaceStyle.Aurora] = new(0xFF100B19, 0xFF161021, 0xFF221A31, 0xFF2F2542, 0xFF3C3053),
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
        // Who turned animations off in Windows wants none here either. The demo has to show them on every PC.
        MotionSettings.AnimationsEnabled = settings.EnableAnimations && (Demo.DemoMode.IsOn || SystemParameters.ClientAreaAnimation);
        SmoothScroll.Glide = settings.Scrolling;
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

        resources["Color.Accent"] = primary;
        resources["Brush.Accent"] = Frozen(new SolidColorBrush(primary));
        resources["Brush.AccentSecondary"] = Frozen(new SolidColorBrush(secondary));
        resources["Brush.AccentSoft"] = Frozen(new SolidColorBrush(WithAlpha(Colors.White, 0x1C)));
        resources["Brush.AccentBorderSoft"] = Frozen(new SolidColorBrush(WithAlpha(Colors.White, 0x38)));
        resources["Brush.AccentGradient"] = resources["Brush.Accent"];
        resources["Brush.AccentTint"] = Frozen(new SolidColorBrush(WithAlpha(primary, 0x26)));
        resources["Brush.AccentEdge"] = Frozen(new SolidColorBrush(WithAlpha(primary, 0x8C)));
        resources["Brush.AccentRail"] = Frozen(new LinearGradientBrush(WithAlpha(primary, 0x3D), WithAlpha(primary, 0x0A), 0));
        resources["Brush.AccentFade"] = Frozen(new LinearGradientBrush(WithAlpha(primary, 0x55), WithAlpha(primary, 0x00), new Point(0, 0), new Point(0, 1)));
        resources["Brush.SecondaryFade"] = Frozen(new LinearGradientBrush(WithAlpha(secondary, 0x44), WithAlpha(secondary, 0x00), new Point(0, 0), new Point(0, 1)));
        resources["Brush.TextOnAccent"] = Frozen(new SolidColorBrush(Luminance(primary) > 0.45 ? Color.FromRgb(0x0A, 0x0B, 0x0E) : Colors.White));
    }

    private static void ApplySurfaces(ResourceDictionary resources, AppSettings settings)
    {
        var p = Palettes[settings.Surface];
        var glass = Math.Clamp(settings.Transparency, 0, 100);
        resources["Brush.Background"] = Solid(p.Page);
        // Only the sidebar is glass, and never so clear that a bright wallpaper swallows its text.
        resources["Brush.WindowTint"] = Frozen(new SolidColorBrush(WithAlpha(Argb(p.Rail), (byte)(255 - (glass * 0.9)))));
        foreach (var (key, color) in new[]
                 {
                     ("Brush.Surface", p.Panel), ("Brush.Panel", p.Panel), ("Brush.Card", p.Panel), ("Brush.Hero", p.Panel), ("Brush.GlassFill", p.Panel),
                     ("Brush.SurfaceRaised", p.Raised), ("Brush.GlassTile", p.Raised), ("Brush.Popup", p.Raised), ("Brush.NodeFill", p.Raised),
                     ("Brush.SurfaceHover", p.Hover),
                 })
        {
            resources[key] = Solid(color);
        }
    }

    private static void ApplyCorners(ResourceDictionary resources, CornerStyle corners)
    {
        var (card, hero, control) = corners switch
        {
            CornerStyle.Sharp => (2.0, 2.0, 2.0),
            CornerStyle.Soft => (16.0, 18.0, 10.0),
            _ => (10.0, 12.0, 6.0),
        };
        resources["Radius.Card"] = new CornerRadius(card);
        resources["Radius.Hero"] = new CornerRadius(hero);
        resources["Radius.Control"] = new CornerRadius(control);
    }

    public const string SanFranciscoText = "SF Pro Text, SF Pro, SF Pro Display, Segoe UI Variable Text, Segoe UI";
    public const string SanFranciscoDisplay = "SF Pro Display, SF Pro, SF Pro Text, Segoe UI Variable Display, Segoe UI";
    public const string SegoeText = "Segoe UI Variable Text, Segoe UI";
    public const string SegoeDisplay = "Segoe UI Variable Display, Segoe UI";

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

    /// <summary>WPF font lists fall back left to right. Auto is the Windows system font.</summary>
    public static (string Text, string Display) ResolveFont(UiFont font) => font switch
    {
        UiFont.SanFrancisco => (SanFranciscoText, SanFranciscoDisplay),
        _ => (SegoeText, SegoeDisplay),
    };

    private static void ApplyFont(ResourceDictionary resources, UiFont font)
    {
        var (text, display) = ResolveFont(font);
        resources["Font.UI"] = new FontFamily(text);
        resources["Font.Display"] = new FontFamily(display);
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

    private static Color Blend(Color a, Color b, double share) => Color.FromRgb(
        (byte)(a.R + ((b.R - a.R) * share)), (byte)(a.G + ((b.G - a.G) * share)), (byte)(a.B + ((b.B - a.B) * share)));

    private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush Solid(uint argb) => Frozen(new SolidColorBrush(Argb(argb)));

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
