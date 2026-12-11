using avgstef.App.Services;
using avgstef.App.ViewModels;

namespace avgstef.UnitTests.App;

public class HeroStatTests
{
    [Theory]
    [InlineData("42%", 0.42)]
    [InlineData("12.5 %", 0.125)]
    [InlineData("3 / 4", 0.75)]
    [InlineData("1 of 4", 0.25)]
    [InlineData("120 GB free (25%)", 0.25)]
    [InlineData("150%", 1.0)]
    public void Hero_stats_read_shares_for_ring_gauges(string value, double expected)
    {
        var stat = new HeroStat("Test", value, "Icon.Info");
        Assert.True(stat.HasProgress);
        Assert.Equal(expected, stat.ProgressValue, 3);
    }

    [Theory]
    [InlineData("—")]
    [InlineData("12")]
    [InlineData("Planned")]
    [InlineData("3 / 0")]
    public void Hero_stats_without_a_share_draw_no_ring(string value)
    {
        var stat = new HeroStat("Test", value, "Icon.Info");
        Assert.False(stat.HasProgress);
    }

    [Fact]
    public void Hero_stat_tooltip_includes_the_explanation()
    {
        var stat = new HeroStat("CPU", "—", "Icon.Cpu") { Hint = HeroStatHints.For("CPU") };
        stat.Value = "37%";
        Assert.Contains("CPU: 37%", stat.ToolTip, StringComparison.Ordinal);
        Assert.Contains("Processor load", stat.ToolTip, StringComparison.Ordinal);
        Assert.Equal(0.37, stat.ProgressValue, 3);
    }
}
