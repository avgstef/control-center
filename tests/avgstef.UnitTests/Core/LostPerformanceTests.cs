using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;

namespace avgstef.UnitTests.Core;

public class LostPerformanceTests
{
    private const ulong Gigabyte = 1UL << 30;

    private static readonly GraphicsAdapter Card = new("NVIDIA GeForce RTX 4070", "32.0.15.9144", null, 12 * Gigabyte, false, "2560 × 1440 @ 144 Hz");
    private static readonly GraphicsAdapter Inside = new("Intel(R) UHD Graphics 770", "31", null, 1 * Gigabyte, false, null);

    private static MemoryModule Module(int speed, string? part = null, string slot = "DIMM_A2", string? bank = null, int? rated = null) => new(slot, 16 * Gigabyte, speed, "Maker", part, rated, bank);

    private static DisplayInfo Display(int now, int most) => new("D1", "Monitor", true, 2560, 1440, now, [60, most], null, null, null);

    private static SpeedFacts Good() => new(
        [Module(6000, "F5-6000J3038F16GX2-TZ5N"), Module(6000, "F5-6000J3038F16GX2-TZ5N", "DIMM_B2")], [Card, Inside], [Display(144, 144)],
        new GraphicsLink("NVIDIA GeForce RTX 4070", 12 * Gigabyte, 16 * Gigabyte, 16, 16), false, null, PowerMode.Balanced, 100);

    private static SpeedFinding Find(SpeedFacts facts, string name) => LostPerformance.Look(facts).Single(f => f.Name == name);

    [Fact]
    public void A_good_pc_has_nothing_to_report()
        => Assert.All(LostPerformance.Look(Good()), f => Assert.True(f.State == SpeedState.Fine, $"{f.Name}: {f.Text}"));

    [Theory]
    [InlineData("F4-3600C16-8GTZR", 3600)]
    [InlineData("F5-6000J3038F16GX2-TZ5N", 6000)]
    [InlineData("CMK32GX4M2B3200C16", 3200)]
    [InlineData("CMH32GX5M2B6000C30", 6000)]
    [InlineData("KF432C16BB/8", 3200)]
    [InlineData("KF560C36BBEK2-32", 6000)]
    [InlineData("HX426C16FB3/8", 2666)]
    [InlineData("BL8G36C16U4B.M8FE1", 3600)]
    [InlineData("TLZGD416G3600HC18JBK", 3600)]
    [InlineData("M378A1K43CB2-CTD", null)]
    [InlineData("HMA81GU6JJR8N-VK", null)]
    [InlineData("99U5701-007.A00G", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_rated_speed_is_read_from_the_part_number(string? part, int? expected) => Assert.Equal(expected, LostPerformance.RatedSpeed(part));

    [Fact]
    public void Memory_below_its_rated_speed_is_found_with_the_way_to_fix_it()
    {
        var finding = Find(Good() with { Memory = [Module(2133, "F4-3600C16-8GTZR"), Module(2133, "F4-3600C16-8GTZR", "DIMM_B2")] }, "Memory speed");
        Assert.Equal(SpeedState.Lost, finding.State);
        Assert.Contains("3600 MT/s but runs at 2133", finding.Text, StringComparison.Ordinal);
        Assert.Contains(finding.Steps, s => s.Contains("XMP", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_module_at_the_basic_speed_is_no_proof()
    {
        Assert.Equal(SpeedState.Unknown, Find(Good() with { Memory = [Module(2133, "ABC"), Module(2133, "ABC", "DIMM_B2")] }, "Memory speed").State);
        Assert.Equal(SpeedState.Lost, Find(Good() with { Memory = [Module(2133, "ABC", rated: 3200), Module(2133, "ABC", "DIMM_B2", rated: 3200)] }, "Memory speed").State);
        Assert.Equal(SpeedState.Unknown, Find(Good() with { Memory = [] }, "Memory speed").State);
    }

    [Fact]
    public void One_channel_is_found_by_count_or_by_the_names_of_the_slots()
    {
        Assert.Equal(SpeedState.Lost, Find(Good() with { Memory = [Module(6000)] }, "Memory modules").State);
        Assert.Equal(SpeedState.Lost, Find(Good() with { Memory = [Module(6000, slot: "ChannelA-DIMM0"), Module(6000, slot: "ChannelA-DIMM1")] }, "Memory modules").State);
        Assert.Equal(SpeedState.Lost, Find(Good() with { Memory = [Module(6000, slot: "DIMM 0", bank: "P0 CHANNEL A"), Module(6000, slot: "DIMM 1", bank: "P0 CHANNEL A")] }, "Memory modules").State);
        Assert.Equal(SpeedState.Fine, Find(Good() with { Memory = [Module(6000, slot: "DIMM 1", bank: "P0 CHANNEL A"), Module(6000, slot: "DIMM 1", bank: "P0 CHANNEL B")] }, "Memory modules").State);
        Assert.Equal(SpeedState.Fine, Find(Good() with { Memory = [Module(6000, slot: "DIMM 0"), Module(6000, slot: "DIMM 1")] }, "Memory modules").State);
        Assert.Equal(SpeedState.Unknown, Find(Good() with { Memory = [Module(6000)], IsLaptop = true }, "Memory modules").State);
    }

    [Fact]
    public void A_slow_screen_leads_to_the_display_page()
    {
        var finding = Find(Good() with { Displays = [Display(60, 240)] }, "Refresh rate");
        Assert.Equal(SpeedState.Lost, finding.State);
        Assert.Equal(ModuleSections.Display, finding.Target);
    }

    [Fact]
    public void A_cable_in_the_mainboard_is_a_mistake_in_a_desktop_and_normal_in_a_laptop()
    {
        var wrong = Good() with { Graphics = [Card with { CurrentMode = null }, Inside with { CurrentMode = "2560 × 1440 @ 60 Hz" }] };
        Assert.Equal(SpeedState.Lost, Find(wrong, "Monitor cable").State);
        Assert.DoesNotContain(LostPerformance.Look(wrong with { IsLaptop = true }), f => f.Name == "Monitor cable");
    }

    [Fact]
    public void Resizable_bar_is_only_judged_where_it_can_exist()
    {
        var off = new GraphicsLink("NVIDIA GeForce RTX 4070", 12 * Gigabyte, 256UL << 20, 16, 16);
        Assert.Equal(SpeedState.Lost, Find(Good() with { Link = off }, "Resizable BAR").State);
        Assert.DoesNotContain(LostPerformance.Look(Good() with { Link = off with { Card = "NVIDIA GeForce GTX 1080" } }), f => f.Name == "Resizable BAR");
        Assert.DoesNotContain(LostPerformance.Look(Good() with { Link = off with { Card = "NVIDIA GeForce RTX 2070 SUPER" } }), f => f.Name == "Resizable BAR");
        Assert.Equal(SpeedState.Unknown, Find(Good() with { Link = null }, "Resizable BAR").State);
    }

    [Theory]
    [InlineData(16, 16, false, SpeedState.Fine)]
    [InlineData(8, 8, false, SpeedState.Fine)]
    [InlineData(8, 16, false, SpeedState.Fine)]
    [InlineData(4, 16, false, SpeedState.Lost)]
    [InlineData(4, 4, false, SpeedState.Lost)]
    [InlineData(1, 16, false, SpeedState.Lost)]
    [InlineData(4, 8, true, SpeedState.Unknown)]
    public void The_slot_is_judged_by_its_lanes(int now, int most, bool laptop, SpeedState expected)
        => Assert.Equal(expected, Find(Good() with { Link = Good().Link! with { Lanes = now, MostLanes = most }, IsLaptop = laptop }, "Graphics card slot").State);

    [Fact]
    public void Power_limits_are_found()
    {
        Assert.Equal(SpeedState.Lost, Find(Good() with { ProcessorMost = 99 }, "Processor limit").State);
        Assert.Equal(SpeedState.Lost, Find(Good() with { Mode = PowerMode.Efficiency }, "Power").State);
        Assert.Equal(SpeedState.Lost, Find(Good() with { OnBattery = true }, "Power").State);
        Assert.DoesNotContain(LostPerformance.Look(Good() with { Mode = null, ProcessorMost = null }), f => f.Name is "Power" or "Processor limit");
    }
}
