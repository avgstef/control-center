using System.Windows.Media;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Modules;

namespace avgstef.UnitTests.App;

public class AppearanceSettingsTests
{
    [Fact]
    public void Defaults_match_the_neon_night_look()
    {
        var settings = new AppSettings();
        Assert.True(AppearancePresets.All.Single(p => p.Id == "neon-night").Matches(settings));
        Assert.Equal(100, settings.InterfaceScale);
        Assert.Equal(DockPosition.Bottom, settings.DockPosition);
        Assert.True(settings.ShowHubConnectors);
    }

    [Fact]
    public void Validator_repairs_bad_appearance_values()
    {
        var settings = new AppSettings
        {
            Surface = (SurfaceStyle)42,
            Glow = (GlowLevel)42,
            Corners = (CornerStyle)42,
            AnimationSpeed = (AnimationSpeed)42,
            DockPosition = (DockPosition)42,
            BackgroundPattern = (BackgroundPattern)42,
            CustomAccentColor = "orange",
            InterfaceScale = 400,
            DisplayName = "  Stef\u0001  ",
        };

        var issues = AppSettingsValidator.Normalize(settings);

        Assert.Equal(SurfaceStyle.Midnight, settings.Surface);
        Assert.Equal(GlowLevel.Normal, settings.Glow);
        Assert.Equal(CornerStyle.Rounded, settings.Corners);
        Assert.Equal(AnimationSpeed.Normal, settings.AnimationSpeed);
        Assert.Equal(DockPosition.Bottom, settings.DockPosition);
        Assert.Equal(BackgroundPattern.None, settings.BackgroundPattern);
        Assert.Equal("#FF7A1A", settings.CustomAccentColor);
        Assert.Equal(AppSettingsValidator.MaxScale, settings.InterfaceScale);
        Assert.Equal("Stef", settings.DisplayName);
        Assert.True(issues.Count >= 8);
    }

    [Theory]
    [InlineData("#FF7A1A", true)]
    [InlineData("#ff7a1a", true)]
    [InlineData("FF7A1A", false)]
    [InlineData("#FF7A1", false)]
    [InlineData("#GG7A1A", false)]
    [InlineData(null, false)]
    public void Hex_colours_are_checked(string? value, bool expected)
        => Assert.Equal(expected, AppSettingsValidator.IsHexColor(value));

    [Fact]
    public void Copying_the_appearance_leaves_other_settings_alone()
    {
        var source = new AppSettings { Accent = AccentTheme.Lime, Surface = SurfaceStyle.Oled, DisplayName = "Stef", LogRetentionDays = 90 };
        var target = new AppSettings();

        target.CopyAppearanceFrom(source);

        Assert.True(target.HasSameAppearance(source));
        Assert.Equal(new AppSettings().LogRetentionDays, target.LogRetentionDays);
        Assert.False(target.HasSameValues(source));
    }

    [Fact]
    public void Every_preset_is_distinct_and_uses_a_named_accent()
    {
        var presets = AppearancePresets.All;
        Assert.Equal(presets.Count, presets.Select(p => p.Id).Distinct().Count());
        Assert.All(presets, p => Assert.NotEqual(AccentTheme.Custom, p.Accent));
        Assert.All(presets, p => Assert.True(ThemeService.Accents.ContainsKey(p.Accent)));
    }
}

public class ThemeColorTests
{
    [Fact]
    public void Every_named_accent_has_colours()
    {
        foreach (var accent in Enum.GetValues<AccentTheme>().Where(a => a != AccentTheme.Custom))
        {
            Assert.True(ThemeService.Accents.ContainsKey(accent), accent.ToString());
        }
    }

    [Fact]
    public void Custom_accent_uses_the_chosen_colour_and_a_contrasting_partner()
    {
        var (primary, secondary) = ThemeService.ResolveAccent(new AppSettings { Accent = AccentTheme.Custom, CustomAccentColor = "#3A86FF" });

        Assert.Equal(Color.FromRgb(0x3A, 0x86, 0xFF), primary);
        Assert.NotEqual(primary, secondary);
    }

    [Fact]
    public void Hue_rotation_round_trips()
    {
        var color = Color.FromRgb(0xFF, 0x7A, 0x1A);
        var back = ThemeService.RotateHue(ThemeService.RotateHue(color, 150), 210);

        Assert.InRange(Math.Abs(back.R - color.R), 0, 2);
        Assert.InRange(Math.Abs(back.G - color.G), 0, 2);
        Assert.InRange(Math.Abs(back.B - color.B), 0, 2);
    }

    [Fact]
    public void Grey_has_no_hue_to_rotate()
        => Assert.Equal(Color.FromRgb(128, 128, 128), ThemeService.RotateHue(Color.FromRgb(128, 128, 128), 90));

    [Fact]
    public void Theme_updates_layout_state_without_a_running_application()
    {
        var state = new AppearanceState();
        var theme = new ThemeService(state);

        theme.Apply(new AppSettings { InterfaceScale = 125, DockPosition = DockPosition.Left, ShowHubConnectors = false, DisplayName = "Stef" });

        Assert.Equal(1.25, state.Scale, 3);
        Assert.True(state.DockOnLeft);
        Assert.False(state.DockAtBottom);
        Assert.False(state.ShowHubConnectors);
        Assert.Equal("Stef", state.DisplayName);
    }
}

public class PageHeroTests
{
    [Fact]
    public void Home_has_no_hero_and_other_pages_do()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        Assert.Null(harness.Shell.Hero);

        harness.Navigation.NavigateTo(ModuleIds.Software);

        var hero = Assert.IsType<PageHeroViewModel>(harness.Shell.Hero);
        Assert.Equal("software", hero.Module.Id);
        Assert.Equal(new[] { ModuleIds.Drivers, ModuleIds.Debloat, ModuleIds.Recovery }, hero.Related.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Available_modules_greet_in_the_hero()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Drivers);

        Assert.Equal(harness.Shell.Hero!.Greeting, harness.Shell.Hero.Overline);
    }

    [Fact]
    public void Planned_modules_say_so_in_the_hero()
    {
        var hero = new PageHeroViewModel(new ModuleDescriptor("future", "Future module", "Something for later.", "Icon.Sparkle", 9, ModuleAvailability.Planned, ["future"], ["One planned capability"]), [], [], "Hello");
        Assert.StartsWith("Planned", hero.Overline, StringComparison.Ordinal);
    }

    [Fact]
    public void Hero_shows_the_page_stats()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Dashboard);

        var hero = harness.Shell.Hero!;
        Assert.True(hero.HasStats);
        Assert.Contains(hero.Stats, s => s.Label == "Health");
    }

    [Fact]
    public void Greeting_uses_the_display_name_or_the_pc_name()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Software);
        Assert.EndsWith("TEST-PC", harness.Shell.Hero!.Greeting, StringComparison.Ordinal);

        harness.Shell.Appearance.DisplayName = "Stef";

        Assert.EndsWith("Stef", harness.Shell.Hero!.Greeting, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_relation_points_at_a_real_module()
    {
        var catalog = new ModuleCatalog();
        foreach (var module in catalog.Modules.Where(m => m.Id != ModuleIds.Home))
        {
            var related = ModuleRelations.For(module.Id);
            Assert.NotEmpty(related);
            Assert.All(related, id => Assert.NotNull(catalog.Find(id)));
            Assert.DoesNotContain(module.Id, related);
        }
    }

    [Fact]
    public void Planned_page_reports_its_phase()
    {
        var module = new ModuleDescriptor("future", "Future module", "Something for later.", "Icon.Sparkle", 9, ModuleAvailability.Planned, ["future"], ["One planned capability"]);
        var page = new PlannedModuleViewModel(module);
        Assert.Equal(module.RoadmapPhase.ToString(System.Globalization.CultureInfo.CurrentCulture), page.HeroStats[1].Value);
    }
}
