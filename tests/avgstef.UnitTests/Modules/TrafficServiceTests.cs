using avgstef.App.Services;
using avgstef.Core.Performance;

namespace avgstef.UnitTests.Modules;

/// <summary>The Network page and the match check share one trace of Windows.</summary>
public sealed class TrafficServiceTests
{
    [Fact]
    public void A_match_check_does_not_end_what_the_network_page_shows()
    {
        var trace = new CountingTrace();
        using var traffic = new TrafficService(trace);
        object check = new(), page = new();

        traffic.Start(check);
        traffic.Start(page);
        traffic.Stop(check);
        Assert.True(traffic.IsRunning);
        Assert.Equal((1, 0), (trace.Starts, trace.Stops));

        traffic.Stop(page);
        Assert.False(traffic.IsRunning);
        Assert.Equal((1, 1), (trace.Starts, trace.Stops));
    }

    [Fact]
    public void The_page_can_open_twice_and_closes_once()
    {
        var trace = new CountingTrace();
        using var traffic = new TrafficService(trace);

        traffic.Start(this);
        traffic.Start(this);
        traffic.Stop(this);
        Assert.False(traffic.IsRunning);
        traffic.Stop(this);
        Assert.Equal((1, 1), (trace.Starts, trace.Stops));

        // Without administrator rights Windows refuses. The next visit asks again.
        trace.Refusal = "This needs administrator rights.";
        traffic.Start(this);
        Assert.False(traffic.IsRunning);
        Assert.Equal(trace.Refusal, traffic.Problem);
        traffic.Stop(this);
        trace.Refusal = null;
        traffic.Start(this);
        Assert.True(traffic.IsRunning);
    }

    private sealed class CountingTrace : ISystemTrace
    {
        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public string? Refusal { get; set; }

        public string? StartFrames() => null;

        public void StopFrames()
        {
        }

        public IReadOnlyList<FrameRecord> ReadFrames() => [];

        public string? StartTraffic()
        {
            if (Refusal is null)
            {
                Starts++;
            }

            return Refusal;
        }

        public void StopTraffic() => Stops++;

        public IReadOnlyList<TrafficRecord> ReadTraffic() => [];
    }
}
