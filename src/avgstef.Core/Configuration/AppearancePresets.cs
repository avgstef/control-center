namespace avgstef.Core.Configuration;

/// <summary>A one-click combination of appearance settings.</summary>
public sealed record AppearancePreset(
    string Id,
    string Name,
    string Description,
    AccentTheme Accent,
    SurfaceStyle Surface,
    GlowLevel Glow,
    CornerStyle Corners,
    BackgroundPattern Pattern)
{
    public void ApplyTo(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Accent = Accent;
        settings.Surface = Surface;
        settings.Glow = Glow;
        settings.Corners = Corners;
        settings.BackgroundPattern = Pattern;
    }

    public bool Matches(AppSettings settings)
        => settings.Accent == Accent && settings.Surface == Surface && settings.Glow == Glow
           && settings.Corners == Corners && settings.BackgroundPattern == Pattern;
}

public static class AppearancePresets
{
    public static IReadOnlyList<AppearancePreset> All { get; } =
    [
        new("graphite", "Graphite", "Smoked glass with orange light.", AccentTheme.Orange, SurfaceStyle.Graphite, GlowLevel.Normal, CornerStyle.Rounded, BackgroundPattern.None),
        new("black", "Black", "Black glass, easy on OLED screens.", AccentTheme.Orange, SurfaceStyle.Oled, GlowLevel.Normal, CornerStyle.Rounded, BackgroundPattern.None),
        new("midnight", "Midnight", "Blue glass with cyan light.", AccentTheme.Cyan, SurfaceStyle.Midnight, GlowLevel.Normal, CornerStyle.Rounded, BackgroundPattern.None),
    ];
}
