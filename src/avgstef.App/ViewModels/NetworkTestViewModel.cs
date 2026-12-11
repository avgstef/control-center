using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.Core.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One latency measurement row.</summary>
public sealed class LatencyRowViewModel : ObservableObject
{
    private LatencyResult? _result;
    private bool _isRunning;

    public LatencyRowViewModel(string name, string detail)
    {
        Name = name;
        Detail = detail;
    }

    public string Name { get; }

    public string Detail { get; }

    public LatencyResult? Result
    {
        get => _result;
        set
        {
            if (SetProperty(ref _result, value))
            {
                OnPropertyChanged(string.Empty);
            }
        }
    }

    public bool IsRunning { get => _isRunning; set { if (SetProperty(ref _isRunning, value)) { OnPropertyChanged(nameof(AverageText)); } } }

    public string AverageText => _isRunning ? "Testing…" : _result?.Average is { } avg ? string.Create(CultureInfo.CurrentCulture, $"{avg:0} ms") : _result is null ? "—" : "No reply";

    public string JitterText => _result?.Jitter is { } jitter ? string.Create(CultureInfo.CurrentCulture, $"±{jitter:0.#} ms") : "—";

    public string LossText => _result is null ? "—" : string.Create(CultureInfo.CurrentCulture, $"{_result.LossPercent:0}% lost");

    public string Quality => _isRunning || _result is null ? string.Empty : _result.Error ?? _result.Quality;

    /// <summary>Bar length 0…1 on a 200 ms scale (shorter is better).</summary>
    public double Bar => _result?.Average is { } avg ? Math.Clamp(avg / 200.0, 0.02, 1) : 0;

    /// <summary>"good", "ok" or "bad", used by the view to colour the bar.</summary>
    public string Grade => _result?.Average switch
    {
        null => "none",
        _ when _result.LossPercent >= 5 => "bad",
        < 60 => "good",
        < 100 => "ok",
        _ => "bad",
    };
}

/// <summary>
/// Network for games: ping to your router and the internet, connection time to game data centres around the world,
/// and DNS speed. Only small test packets are sent.
/// </summary>
public sealed class NetworkTestViewModel : ObservableObject
{
    private const int Samples = 10;

    private readonly INetworkProbe _probe;
    private CancellationTokenSource? _run;
    private string? _summary;
    private bool _isRunning;

    public NetworkTestViewModel(INetworkProbe probe)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        RunLatencyCommand = new AsyncRelayCommand(RunLatencyAsync, () => !IsRunning);
        RunDnsCommand = new AsyncRelayCommand(RunDnsAsync, () => !IsRunning);
        CancelCommand = new RelayCommand(() => _run?.Cancel(), () => IsRunning);
        foreach (var target in LatencyTargets.Regions)
        {
            Regions.Add(new LatencyRowViewModel(target.Name, "Game data centre"));
        }

        foreach (var (name, address) in LatencyTargets.DnsServers)
        {
            DnsServers.Add(new LatencyRowViewModel(name, address));
        }
    }

    public LatencyRowViewModel Router { get; } = new("Your router", "Wi-Fi or cable to the router");

    public LatencyRowViewModel Internet { get; } = new("Internet", "Ping to 1.1.1.1");

    public ObservableCollection<LatencyRowViewModel> Regions { get; } = [];

    public ObservableCollection<LatencyRowViewModel> DnsServers { get; } = [];

    public IAsyncRelayCommand RunLatencyCommand { get; }

    public IAsyncRelayCommand RunDnsCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RunLatencyCommand.NotifyCanExecuteChanged();
                RunDnsCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    internal async Task RunLatencyAsync()
    {
        using var run = Begin();
        try
        {
            var token = run.Token;
            Router.IsRunning = true;
            var gateway = _probe.FindGateway();
            Router.Result = gateway is null
                ? new LatencyResult(Router.Name, [], "No router found")
                : await _probe.PingAsync(Router.Name, gateway, Samples, token);
            Router.IsRunning = false;

            Internet.IsRunning = true;
            Internet.Result = await _probe.PingAsync(Internet.Name, "1.1.1.1", Samples, token);
            Internet.IsRunning = false;

            // Regions in parallel, a few at a time, so the whole test takes seconds rather than minutes.
            using var gate = new SemaphoreSlim(4);
            var tasks = LatencyTargets.Regions.Zip(Regions).Select(async pair =>
            {
                await gate.WaitAsync(token);
                try
                {
                    pair.Second.IsRunning = true;
                    pair.Second.Result = await _probe.ConnectAsync(pair.First, 5, token);
                }
                finally
                {
                    pair.Second.IsRunning = false;
                    gate.Release();
                }
            }).ToList();
            await Task.WhenAll(tasks);
            Summary = BuildSummary();
        }
        catch (OperationCanceledException)
        {
            Summary = "Test stopped.";
        }
        finally
        {
            End();
        }
    }

    internal async Task RunDnsAsync()
    {
        using var run = Begin();
        try
        {
            foreach (var row in DnsServers)
            {
                row.IsRunning = true;
                row.Result = await _probe.DnsAsync(row.Name, row.Detail, LatencyTargets.DnsTestNames, run.Token);
                row.IsRunning = false;
            }

            var best = DnsServers.Where(r => r.Result?.Average is not null).OrderBy(r => r.Result!.Average).FirstOrDefault();
            Summary = best is null
                ? "No DNS server replied. Your network may block DNS to outside servers."
                : $"Fastest DNS here: {best.Name} ({best.Detail}, {best.AverageText}). DNS only affects how quickly games and launchers find their servers, not in-game ping.";
        }
        catch (OperationCanceledException)
        {
            Summary = "Test stopped.";
        }
        finally
        {
            End();
        }
    }

    internal string BuildSummary()
    {
        var parts = new List<string>();
        if (Router.Result is { Average: { } router } routerResult)
        {
            parts.Add(router > 10 || routerResult.LossPercent > 0
                ? string.Create(CultureInfo.CurrentCulture, $"Your router answers in {router:0} ms{(routerResult.LossPercent > 0 ? $" with {routerResult.LossPercent:0}% loss" : string.Empty)}: Wi-Fi is adding delay. A cable or a 5 GHz/6 GHz connection fixes most lag spikes.")
                : "The connection to your router is clean.");
        }

        var best = Regions.Where(r => r.Result?.Average is not null).OrderBy(r => r.Result!.Average).FirstOrDefault();
        if (best is not null)
        {
            parts.Add($"Closest game region: {best.Name} ({best.AverageText}). Pick it in games that let you choose a server.");
        }

        if (Internet.Result is { Jitter: > 15 })
        {
            parts.Add("Jitter is high: something else on your network (downloads, streaming, cloud backup) is competing. The bufferbloat fix under Tweaks can help.");
        }

        return parts.Count == 0 ? "No results: check that you are online." : string.Join(" ", parts);
    }

    private CancellationTokenSource Begin()
    {
        _run = new CancellationTokenSource();
        IsRunning = true;
        Summary = null;
        return _run;
    }

    private void End()
    {
        IsRunning = false;
        _run = null;
    }
}
