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
        new("neon-night", "Neon Night", "Orange glow on midnight blue. The avgstef classic.", AccentTheme.Orange, SurfaceStyle.Midnight, GlowLevel.Normal, CornerStyle.Rounded, BackgroundPattern.None),
        new("cyber-ice", "Cyber Ice", "Electric cyan, vivid glow and a fine grid.", AccentTheme.Cyan, SurfaceStyle.Midnight, GlowLevel.Vivid, CornerStyle.Rounded, BackgroundPattern.Grid),
        new("synthwave", "Synthwave", "Magenta neon over an aurora sky.", AccentTheme.Magenta, SurfaceStyle.Aurora, GlowLevel.Vivid, CornerStyle.Soft, BackgroundPattern.Grid),
        new("royal", "Royal", "Violet and soft shapes.", AccentTheme.Violet, SurfaceStyle.Aurora, GlowLevel.Normal, CornerStyle.Soft, BackgroundPattern.Dots),
        new("forest", "Forest", "Lime on graphite, calm and earthy.", AccentTheme.Lime, SurfaceStyle.Graphite, GlowLevel.Soft, CornerStyle.Rounded, BackgroundPattern.Dots),
        new("ember", "Ember", "Gold and warm graphite.", AccentTheme.Gold, SurfaceStyle.Graphite, GlowLevel.Normal, CornerStyle.Rounded, BackgroundPattern.None),
        new("stealth", "Stealth", "Pure black, sharp corners, no glow. Easy on OLED screens.", AccentTheme.Ice, SurfaceStyle.Oled, GlowLevel.Off, CornerStyle.Sharp, BackgroundPattern.None),
    ];
}
