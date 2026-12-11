using avgstef.App.ViewModels;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using avgstef.Modules;

namespace avgstef.UnitTests.App;

public class HubLayoutTests
{
    private static readonly IReadOnlyList<ModuleDescriptor> Modules = new ModuleCatalog().Modules
        .Where(m => m.Id is not (ModuleIds.Home or ModuleIds.Settings)).ToList();

    [Fact]
    public void Every_node_lies_inside_the_canvas_above_the_device_line()
    {
        var nodes = HubLayout.CreateNodes(Modules);

        Assert.Equal(Modules.Count, nodes.Count);
        Assert.All(nodes, n =>
        {
            Assert.InRange(n.Left, 0, HubLayout.CanvasWidth - HubNodeViewModel.LabelWidth);
            Assert.InRange(n.Top, 0, HubLayout.CanvasHeight);
            Assert.StartsWith("M560,300 Q", n.ConnectorData, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Layout_is_symmetric_and_staggered()
    {
        var nodes = HubLayout.CreateNodes(Modules);
        var first = nodes[0];
        var last = nodes[^1];

        Assert.Equal(HubLayout.CanvasWidth - first.X, last.X, precision: 0);
        Assert.Equal(first.Y, last.Y, precision: 0);
        Assert.True(nodes.Zip(nodes.Skip(1)).All(p => p.Second.EntranceDelay > p.First.EntranceDelay));
    }

    [Fact]
    public void Neighbouring_bubbles_do_not_overlap()
    {
        var nodes = HubLayout.CreateNodes(Modules);
        foreach (var (a, b) in nodes.Zip(nodes.Skip(1)))
        {
            var distance = Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
            Assert.True(distance > HubNodeViewModel.NodeSize + 20, $"{a.Title} and {b.Title} are {distance:0} apart");
        }
    }

    [Fact]
    public void Labels_never_overlap_other_bubbles_or_labels()
    {
        // Bubble = 72 px square around the centre; label = LabelWidth x 22 px just below the bubble.
        static (double L, double T, double R, double B)[] Boxes(HubNodeViewModel n) =>
        [
            (n.X - 36, n.Y - 36, n.X + 36, n.Y + 36),
            (n.X - (HubNodeViewModel.LabelWidth / 2), n.Y + 42, n.X + (HubNodeViewModel.LabelWidth / 2), n.Y + 64),
        ];

        static bool Overlap((double L, double T, double R, double B) a, (double L, double T, double R, double B) b)
            => a.L < b.R && b.L < a.R && a.T < b.B && b.T < a.B;

        var nodes = HubLayout.CreateNodes(Modules);
        for (var i = 0; i < nodes.Count; i++)
        {
            for (var j = i + 1; j < nodes.Count; j++)
            {
                foreach (var a in Boxes(nodes[i]))
                {
                    foreach (var b in Boxes(nodes[j]))
                    {
                        Assert.False(Overlap(a, b), $"{nodes[i].Title} overlaps {nodes[j].Title}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Single_module_sits_at_the_top()
    {
        var node = Assert.Single(HubLayout.CreateNodes([Modules[0]]));
        Assert.Equal(HubLayout.CanvasWidth / 2, node.X, precision: 0);
    }
}

public class HomeViewModelTests
{
    [Fact]
    public void Shows_live_and_static_values_and_excludes_home_and_settings_from_the_hub()
    {
        var harness = new ShellHarness();
        var home = harness.CreateHome();

        home.OnNavigatedTo();
        home.ApplySample(new PerformanceSample(DateTimeOffset.Now, 37, new MemoryStatus(100, 40), null, BatteryStatus.NoBattery));

        Assert.Equal("TEST-PC", home.MachineName);
        Assert.Equal("Windows 11 Pro 24H2 · build 26100.2605", home.WindowsLabel);
        Assert.Equal("Good evening", home.Greeting);
        Assert.Equal("37%", home.CpuText);
        Assert.Equal("60%", home.MemoryText);
        Assert.Equal("Test GPU 4090", home.GraphicsText);
        Assert.Equal("Everything looks good", home.StatusTitle);
        Assert.DoesNotContain(home.Nodes, n => n.Id is ModuleIds.Home or ModuleIds.Settings);
        Assert.Equal(home.ReadyCount + home.PlannedCount, home.Nodes.Count);
    }

    [Fact]
    public void Clicking_a_bubble_navigates()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        var home = harness.CreateHome();

        home.OpenModuleCommand.Execute(ModuleIds.Software);

        Assert.Equal(ModuleIds.Software, harness.Shell.SelectedModule?.Id);
    }

    [Fact]
    public void Every_bubble_is_ready_now_that_all_phases_are_built()
    {
        var home = new ShellHarness().CreateHome();
        Assert.All(home.Nodes, n => Assert.True(n.IsAvailable, n.Id));
        Assert.All(home.Nodes, n => Assert.Equal("Ready", n.StatusText));
        Assert.Equal(0, home.PlannedCount);
    }
}
