using avgstef.Core.BlindTest;
using avgstef.Core.Hud;
using avgstef.Core.Modules;
using avgstef.Modules;

namespace avgstef.UnitTests.Core;

public class BlindTestTests
{
    [Fact]
    public void Verdict_needs_a_score_that_luck_rarely_reaches()
    {
        Assert.Equal(10, BlindTestVerdict.NeededFor(12));
        Assert.True(BlindTestVerdict.For(10, 12).CanTell);
        Assert.False(BlindTestVerdict.For(9, 12).CanTell);
        Assert.False(BlindTestVerdict.For(0, 0).CanTell);
    }

    [Theory]
    [InlineData(12, 12, 1.0 / 4096)]
    [InlineData(11, 12, 13.0 / 4096)]
    [InlineData(10, 12, 79.0 / 4096)]
    [InlineData(0, 12, 1.0)]
    public void Chance_matches_the_coin_flip_count(int correct, int rounds, double expected)
        => Assert.Equal(expected, BlindTestVerdict.ChanceOfAtLeast(correct, rounds), 10);

    [Fact]
    public void Run_scores_guesses_and_stops_after_the_last_round()
    {
        var run = new BlindTestRun(BlindTestPlanner.Practice, [BlindChoice.A, BlindChoice.B, BlindChoice.B]);

        Assert.Equal(1, run.CurrentRound);
        Assert.True(run.Guess(BlindChoice.A));
        Assert.True(run.Guess(BlindChoice.A));
        Assert.Equal(3, run.CurrentRound);
        Assert.True(run.Guess(BlindChoice.B));

        Assert.True(run.IsComplete);
        Assert.Equal(2, run.Correct);
        Assert.False(run.Guess(BlindChoice.A));
        Assert.Equal([true, false, true], run.Rounds.Select(r => r.IsCorrect));
    }

    [Fact]
    public void Fast_screens_get_real_tests_and_slow_ones_only_the_warm_up()
    {
        Assert.Equal([(60, 165), (120, 165)], Rates([60, 100, 120, 144, 165]));
        Assert.Empty(Rates([60]));
        Assert.Empty(Rates([]));
        Assert.Empty(Rates([59, 60]));
        Assert.Equal([(60, 144)], Rates([24, 60, 144]));
    }

    [Fact]
    public void Every_switch_ends_on_the_target_and_blinks_equally_often()
    {
        int[] rates = [60, 120, 165];
        foreach (var current in new[] { 60, 165 })
        {
            foreach (var target in new[] { 60, 165 })
            {
                var steps = BlindTestPlanner.SwitchSteps(current, target, rates);
                Assert.Equal(target, steps[^1]);
                Assert.Equal(2, steps.Count);
                Assert.NotEqual(current, steps[0]);
            }
        }
    }

    private static List<(int, int)> Rates(int[] available)
        => BlindTestPlanner.For(available).Where(t => !t.RunsInsideApp).Select(t => (t.RateA!.Value, t.RateB!.Value)).ToList();
}

public class HudConfigTests
{
    [Fact]
    public void Damaged_values_are_repaired()
    {
        var config = new HudConfig();
        config.Overlay.Strength = 900;
        config.Overlay.Style = (OverlayStyle)44;
        config.Overlay.Corner = (OverlayCorner)(-1);
        config.Overlay.Metrics = [OverlayMetric.Ping, OverlayMetric.Ping, (OverlayMetric)99];
        config.Widgets["gone"] = new WidgetPlacement { Enabled = true };
        config.Widgets[WidgetIds.Pc] = new WidgetPlacement { Enabled = true, Left = double.NaN };

        config.Normalize();

        Assert.Equal(100, config.Overlay.Strength);
        Assert.Equal(OverlayStyle.Line, config.Overlay.Style);
        Assert.Equal(OverlayCorner.TopLeft, config.Overlay.Corner);
        Assert.Equal([OverlayMetric.Ping], config.Overlay.Metrics);
        Assert.Equal([WidgetIds.Pc], config.Widgets.Keys);
        Assert.Equal(40, config.Widgets[WidgetIds.Pc].Left);
    }

    [Fact]
    public void Clone_shares_nothing()
    {
        var config = new HudConfig();
        config.Widget(WidgetIds.Ping).Enabled = true;
        var copy = config.Clone();

        copy.Widget(WidgetIds.Ping).Enabled = false;
        copy.Overlay.Metrics.Clear();

        Assert.True(config.Widget(WidgetIds.Ping).Enabled);
        Assert.NotEmpty(config.Overlay.Metrics);
    }

    [Fact]
    public void Only_something_on_the_desktop_keeps_avgstef_in_the_background()
    {
        var config = new HudConfig();
        Assert.False(config.NeedsBackground);
        config.Overlay.Enabled = true;
        Assert.True(config.NeedsBackground);
        config.KeepInTray = false;
        Assert.False(config.NeedsBackground);
    }

    [Fact]
    public void Default_places_are_on_the_grid()
    {
        foreach (var id in WidgetIds.All)
        {
            var place = HudConfig.DefaultPlace(id);
            var (left, top) = WidgetGrid.Snap(place.Left, place.Top);
            Assert.InRange(left - place.Left, -5, 5);
            Assert.InRange(top - place.Top, -5, 5);
        }
    }
}

public class ModuleSectionTests
{
    [Fact]
    public void Every_module_except_settings_belongs_to_a_place_in_the_rail()
    {
        foreach (var module in new ModuleCatalog().Modules)
        {
            var section = ModuleSections.SectionOf(module.Id);
            if (module.Id == ModuleIds.Settings)
            {
                Assert.Null(section);
            }
            else
            {
                Assert.Contains(section, ModuleSections.Rail);
            }
        }
    }
}
