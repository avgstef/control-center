using avgstef.Core.Gaming;
using avgstef.Core.Hud;
using avgstef.Core.Performance;
using Xunit;

namespace avgstef.UnitTests.Core;

public class FanTests
{
    private static FanSetting Curve(IReadOnlyList<FanPoint>? points = null) => new() { Mode = FanMode.Curve, Curve = [.. points ?? FanSetting.Balanced] };

    [Fact]
    public void Curve_is_followed_between_its_points()
    {
        Assert.Equal(25, FanSetting.Evaluate(FanSetting.Balanced, 10));
        Assert.Equal(52.5, FanSetting.Evaluate(FanSetting.Balanced, 61));
        Assert.Equal(100, FanSetting.Evaluate(FanSetting.Balanced, 99));
    }

    [Fact]
    public void Automatic_leaves_the_fan_to_the_manufacturer() => Assert.Null(new FanGovernor().Next(new FanSetting(), 95, 1));

    [Fact]
    public void Fan_speeds_up_at_once_and_slows_down_gently()
    {
        var fan = new FanGovernor();
        fan.Next(Curve(), 40, 1);
        Assert.Equal(60, fan.Next(Curve(), 66, 1));
        Assert.Equal(56, fan.Next(Curve(), 40, 1));
        Assert.Equal(48, fan.Next(Curve(), 40, 2));
    }

    [Fact]
    public void Small_temperature_changes_do_not_move_the_fan()
    {
        var fan = new FanGovernor();
        var speed = fan.Next(Curve(), 60, 1);
        Assert.Equal(speed, fan.Next(Curve(), 58, 1));
        Assert.Equal(speed, fan.Next(Curve(), 59, 1));
    }

    [Fact]
    public void Safety_limit_beats_every_setting()
    {
        var slow = new FanSetting { Mode = FanMode.Fixed, FixedSpeed = 0 };
        Assert.Equal(0, new FanGovernor().Next(slow, 60, 1));
        Assert.Equal(100, new FanGovernor().Next(slow, FanGovernor.DefaultLimit, 1));
    }

    [Fact]
    public void Without_a_temperature_the_manufacturer_takes_over()
    {
        var fan = new FanGovernor();
        var speed = fan.Next(Curve(), 66, 1);
        Assert.Equal(speed, fan.Next(Curve(), null, 1));
        Assert.Equal(speed, fan.Next(Curve(), double.NaN, 1));
        Assert.Null(fan.Next(Curve(), null, 1));
    }

    [Fact]
    public void Fan_never_runs_at_a_speed_where_it_stalls()
    {
        var setting = new FanSetting { Mode = FanMode.Fixed, FixedSpeed = 14 };
        Assert.Equal(FanGovernor.LowestTurning, new FanGovernor().Next(setting, 50, 1));
        Assert.Equal(30, new FanGovernor().Next(setting, 50, 1, lowest: 30));
    }

    [Fact]
    public void Dragging_a_point_keeps_the_curve_rising()
    {
        var setting = Curve();
        setting.Move(2, 90, 95);
        Assert.Equal(new FanPoint(90, 95), setting.Curve[2]);
        for (var i = 1; i < setting.Curve.Count; i++)
        {
            Assert.True(setting.Curve[i].Temperature > setting.Curve[i - 1].Temperature);
            Assert.True(setting.Curve[i].Speed >= setting.Curve[i - 1].Speed);
        }

        setting.Move(5, 0, 5);
        Assert.True(setting.Curve[0].Temperature >= FanSetting.MinTemperature);
        Assert.All(setting.Curve, p => Assert.True(p.Speed <= 5));
    }

    [Fact]
    public void Damaged_curves_are_repaired()
    {
        var setting = new FanSetting { Mode = (FanMode)9, FixedSpeed = double.NaN, Curve = [new(50, 10)] };
        setting.Normalize();
        Assert.Equal(FanMode.Automatic, setting.Mode);
        Assert.Equal(FanSetting.Points, setting.Curve.Count);
        setting.Curve = [new(90, 90), new(50, 80), new(50, 10), new(50, 20), new(500, 900), new(20, 0)];
        setting.Normalize();
        for (var i = 1; i < setting.Curve.Count; i++)
        {
            Assert.True(setting.Curve[i].Temperature > setting.Curve[i - 1].Temperature);
            Assert.True(setting.Curve[i].Speed >= setting.Curve[i - 1].Speed);
        }

        Assert.True(setting.Curve[^1].Temperature <= FanSetting.MaxTemperature);
    }
}

public class ProfileTests
{
    [Fact]
    public void Built_in_profiles_always_exist_and_never_overclock()
    {
        var config = new PerformanceConfig { Profiles = [], Active = "gone" };
        config.Normalize();
        Assert.Equal(3, config.Profiles.Count);
        Assert.Equal(PerformanceProfiles.Standard, config.Current.Id);
        Assert.All(config.Profiles, p => Assert.False(p.Graphics.IsOverclocked));
        Assert.All(config.Profiles, p => Assert.True(p.IsBuiltIn));
    }

    [Fact]
    public void Games_lose_a_profile_that_was_deleted()
    {
        var config = new PerformanceConfig { Games = new() { ["steam:730"] = "fast", ["steam:1"] = "gone" } };
        config.Normalize();
        Assert.Equal("fast", config.Games["STEAM:730"]);
        Assert.False(config.Games.ContainsKey("steam:1"));
    }

    [Fact]
    public void Clocks_count_as_tested_only_up_to_what_was_tested()
    {
        var config = new PerformanceConfig { Proven = [new GraphicsTuning { Core = 100, Memory = 500 }] };
        Assert.True(config.IsProven(new GraphicsTuning { Core = 60, Memory = 500 }));
        Assert.True(config.IsProven(new GraphicsTuning { Core = -50, Power = 120 }));
        Assert.False(config.IsProven(new GraphicsTuning { Core = 101 }));
        Assert.False(config.IsProven(new GraphicsTuning { Core = 100, Power = 115 }));
    }

    [Fact]
    public void Clone_is_independent()
    {
        var config = new PerformanceConfig();
        var copy = config.Clone();
        copy.Profiles[0].Fan.Move(0, 25, 90);
        copy.Profiles[0].Graphics.Core = 50;
        Assert.Equal(25, config.Profiles[0].Fan.Curve[0].Speed);
        Assert.Equal(0, config.Profiles[0].Graphics.Core);
    }

    [Fact]
    public void Values_outside_the_limits_are_cut()
    {
        var tuning = new GraphicsTuning { Power = 900, Core = 9000, Memory = -9000 };
        tuning.Normalize();
        Assert.Equal(150, tuning.Power);
        Assert.Equal(GraphicsTuning.MaxCore, tuning.Core);
        Assert.Equal(GraphicsTuning.MinMemory, tuning.Memory);
    }
}

public class FrameTests
{
    [Fact]
    public void Steady_frames_give_the_same_rate_everywhere()
    {
        var stats = FrameStatistics.From(Enumerable.Repeat(10.0, 1000).ToList())!;
        Assert.Equal(100, stats.Average, 3);
        Assert.Equal(100, stats.Low1, 3);
        Assert.Equal(0, stats.Stutters);
        Assert.Equal(10, stats.Seconds, 3);
    }

    [Fact]
    public void Slow_frames_lower_the_lows_and_count_as_stutter()
    {
        var times = Enumerable.Repeat(8.0, 990).ToList();
        for (var i = 0; i < 10; i++)
        {
            times.Insert(i * 90, 50);
        }

        var stats = FrameStatistics.From(times)!;
        Assert.Equal(20, stats.Low1, 3);
        Assert.Equal(10, stats.Stutters);
        Assert.InRange(stats.Average, 115, 121);
    }

    [Fact]
    public void Loading_screens_are_left_out()
    {
        var times = Enumerable.Repeat(10.0, 500).Append(9000).ToList();
        Assert.Equal(100, FrameStatistics.From(times)!.Low01, 3);
        Assert.Null(FrameStatistics.From([5, 5]));
    }

    [Fact]
    public void Graph_shows_the_frame_rate_over_time()
    {
        var graph = FrameStatistics.Graph([.. Enumerable.Repeat(10.0, 500), .. Enumerable.Repeat(20.0, 250)], 10);
        Assert.InRange(graph.Count, 9, 10);
        Assert.Equal(100, graph[0], 0);
        Assert.Equal(50, graph[^1], 0);
    }

    [Fact]
    public void Each_picture_counts_once_even_when_two_parts_of_Windows_report_it()
    {
        var counter = new FrameCounter();
        var records = new List<FrameRecord>();
        for (var i = 0; i < 200; i++)
        {
            records.Add(new FrameRecord(i * 100_000L, 7, FrameSource.Dxgi));
            records.Add(new FrameRecord((i * 100_000L) + 900, 7, FrameSource.Kernel));
            records.Add(new FrameRecord(i * 200_000L, 9, FrameSource.Kernel));
        }

        counter.Add(records);
        Assert.Equal(100, counter.FramesPerSecond(7)!.Value, 0);
        Assert.Equal(50, counter.FramesPerSecond(9)!.Value, 0);
        Assert.Null(counter.FramesPerSecond(8));
    }

    [Fact]
    public void Old_pictures_are_forgotten()
    {
        var counter = new FrameCounter();
        counter.Add([.. Enumerable.Range(0, 100).Select(i => new FrameRecord(i * 100_000L, 1, FrameSource.Dxgi))]);
        counter.Add([.. Enumerable.Range(0, 100).Select(i => new FrameRecord(TimeSpan.TicksPerMinute + (i * 100_000L), 2, FrameSource.Dxgi))]);
        Assert.Equal(2, counter.Processes.Single());
    }

    [Theory]
    [InlineData(100, 60, 101, 61, "No real difference")]
    [InlineData(100, 60, 112, 70, "12% more frames and smoother")]
    [InlineData(100, 60, 110, 45, "but less smooth")]
    [InlineData(100, 60, 100, 75, "The same frame rate, but smoother")]
    public void Comparison_says_only_what_the_numbers_show(double a, double aLow, double b, double bLow, string expected)
        => Assert.Contains(expected, FrameComparison.Verdict(new FrameRun { Average = a, Low1 = aLow }, new FrameRun { Average = b, Low1 = bLow }), StringComparison.Ordinal);
}

public class CrosshairAndShortcutTests
{
    [Theory]
    [InlineData("shift + ctrl+k", "Ctrl+Shift+K")]
    [InlineData("f9", "F9")]
    [InlineData("", "")]
    [InlineData("k", null)]
    [InlineData("Shift+K", null)]
    [InlineData("Ctrl+K+L", null)]
    [InlineData("Ctrl", null)]
    public void Shortcuts_are_cleaned(string text, string? expected) => Assert.Equal(expected, Hotkeys.Clean(text));

    [Fact]
    public void Two_actions_never_share_a_shortcut()
    {
        var config = new HudConfig();
        config.Shortcuts[HotkeyAction.Crosshair] = "alt+o";
        config.Shortcuts[HotkeyAction.Boost] = "nonsense!";
        config.Normalize();
        Assert.Equal("Alt+O", config.Shortcuts[HotkeyAction.Overlay]);
        Assert.Equal(string.Empty, config.Shortcuts[HotkeyAction.Crosshair]);
        Assert.Equal(string.Empty, config.Shortcuts[HotkeyAction.Boost]);
        Assert.Equal(Hotkeys.Defaults.Count, config.Shortcuts.Count);
    }

    [Fact]
    public void Crosshair_is_symmetric()
    {
        var bars = new CrosshairConfig { CenterDot = true }.Bars();
        Assert.Equal(5, bars.Count);
        Assert.Equal(0, bars.Sum(b => b.Left + (b.Width / 2)), 6);
        Assert.Equal(0, bars.Sum(b => b.Top + (b.Height / 2)), 6);
        Assert.Equal(3, new CrosshairConfig { Shape = CrosshairShape.T }.Bars().Count);
    }

    [Fact]
    public void Damaged_crosshair_is_repaired()
    {
        var c = new CrosshairConfig { Size = 900, Color = "red", Opacity = 0, Shape = (CrosshairShape)44 };
        c.Normalize();
        Assert.Equal(40, c.Size);
        Assert.Equal("#00FF7F", c.Color);
        Assert.Equal(20, c.Opacity);
        Assert.Equal(CrosshairShape.Cross, c.Shape);
    }
}

public class DnsTests
{
    [Fact]
    public void Commands_are_fixed_and_checked()
    {
        var commands = DnsCommands.Build("Ethernet 2", ["1.1.1.1", "1.0.0.1"], v6: false);
        Assert.Equal(2, commands.Count);
        Assert.Contains("name=Ethernet 2", commands[0]);
        Assert.Contains("index=2", commands[1]);
        Assert.Contains("source=dhcp", DnsCommands.Build("Wi-Fi", [], v6: true)[0]);
        Assert.Throws<ArgumentException>(() => DnsCommands.Build("Wi-Fi", ["1.1.1.1 & calc"], v6: false));
        Assert.Throws<ArgumentException>(() => DnsCommands.Build("Wi-Fi", ["::1"], v6: false));
    }

    [Fact]
    public void Known_services_are_recognised()
    {
        Assert.Equal("Quad9", DnsServices.Of(["9.9.9.9"])?.Name);
        Assert.Null(DnsServices.Of(["192.168.0.1"]));
        Assert.All(DnsServices.All, s => Assert.Equal(2, DnsCommands.Build("x", s.V6, v6: true).Count));
    }
}
