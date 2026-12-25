using avgstef.Modules.Changes;
using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Gaming;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>A DNS service with its measured speed.</summary>
public sealed class DnsRow(string name, string note, DnsService? service, IAsyncRelayCommand use) : ObservableObject
{
    private double? _milliseconds;
    private bool _isActive;
    private bool _isFastest;
    private bool _isTesting;

    public string Name { get; } = name;

    public string Note { get; } = note;

    public DnsService? Service { get; } = service;

    public IAsyncRelayCommand UseCommand { get; } = use;

    public double? Milliseconds { get => _milliseconds; set { if (SetProperty(ref _milliseconds, value)) { OnPropertyChanged(nameof(Speed)); } } }

    public bool IsTesting { get => _isTesting; set { if (SetProperty(ref _isTesting, value)) { OnPropertyChanged(nameof(Speed)); } } }

    public string Speed => _isTesting ? "Testing" : _milliseconds is { } ms ? $"{ms:0.#} ms" : string.Empty;

    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }

    public bool IsFastest { get => _isFastest; set => SetProperty(ref _isFastest, value); }
}

/// <summary>One program in the list of connections.</summary>
public sealed record TrafficRow(string Name, string Down, string Up, string Total, double Share);

/// <summary>The Network page: DNS, delay to game servers, and which program uses the connection.</summary>
public sealed class NetworkViewModel : ObservableObject, IPageLifecycle
{
    private readonly IDnsSwitcher _dns;
    private readonly INetworkProbe _probe;
    private readonly TrafficService _traffic;
    private readonly DnsBackupStore _backup;
    private readonly IElevationService _elevation;
    private AdapterDns? _adapter;
    private string? _dnsMessage;
    private bool _isTestingDns;
    private bool _isShown;

    private readonly ChangeLedger? _ledger;

    public NetworkViewModel(IDnsSwitcher dns, INetworkProbe probe, TrafficService traffic, DnsBackupStore backup, NetworkTestViewModel ping, IElevationService elevation, ChangeLedger? ledger = null)
    {
        _ledger = ledger;
        _dns = dns ?? throw new ArgumentNullException(nameof(dns));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _traffic = traffic ?? throw new ArgumentNullException(nameof(traffic));
        _backup = backup ?? throw new ArgumentNullException(nameof(backup));
        Ping = ping ?? throw new ArgumentNullException(nameof(ping));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        TestDnsCommand = new AsyncRelayCommand(TestDnsAsync, () => !_isTestingDns);
        RestartAsAdminCommand = new RelayCommand(() => DnsMessage = _elevation.RestartElevated().Message);
        Services =
        [
            new DnsRow("Your router", "What your provider gives you", null, new AsyncRelayCommand(() => UseAsync(null))),
            .. DnsServices.All.Select(s => new DnsRow(s.Name, s.Note, s, new AsyncRelayCommand(() => UseAsync(s)))),
        ];
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => _backup.Current is { V4.Count: > 0 } b && b.Adapter == _adapter?.Name);
        _traffic.Updated += (_, _) => ShowTraffic();
    }

    public NetworkTestViewModel Ping { get; }

    public IReadOnlyList<DnsRow> Services { get; }

    public IAsyncRelayCommand TestDnsCommand { get; }

    public IAsyncRelayCommand UndoCommand { get; }

    public IRelayCommand RestartAsAdminCommand { get; }

    public bool CanUndo => UndoCommand.CanExecute(null);

    public bool NeedsAdmin => !_elevation.IsElevated && !DemoMode.IsOn;

    public string AdapterText => _adapter is null ? "Not connected" : $"{_adapter.Name} uses {string.Join(", ", _adapter.InUse.Take(2))}";

    public string? DnsMessage { get => _dnsMessage; private set => SetProperty(ref _dnsMessage, value); }

    public ObservableCollection<TrafficRow> Traffic { get; } = [];

    public bool HasTraffic => Traffic.Count > 0;

    public string TrafficNote => _traffic.Problem ?? "Waiting for the first packets";

    public string DownText => Rate(_traffic.Down);

    public string UpText => Rate(_traffic.Up);

    /// <summary>Megabits per second for the graph.</summary>
    public double DownGraph => _traffic.Down * 8 / 1e6;

    /// <summary>Top of the graph: the fastest moment since the page was opened.</summary>
    public double DownMost { get; private set; } = 5;

    public void OnNavigatedTo()
    {
        _isShown = true;
        _traffic.Start(this);
        _ = ReadAsync();
    }

    public void OnNavigatedFrom()
    {
        _isShown = false;
        _traffic.Stop(this);
        DnsMessage = null;
    }

    internal static string Rate(double bytesPerSecond)
    {
        var bits = bytesPerSecond * 8;
        return bits switch
        {
            >= 1e6 => (bits / 1e6).ToString("0.#", CultureInfo.CurrentCulture) + " Mbit/s",
            >= 1e3 => (bits / 1e3).ToString("0", CultureInfo.CurrentCulture) + " kbit/s",
            _ => "0",
        };
    }

    private async Task ReadAsync()
    {
        _adapter = await Task.Run(_dns.Read);
        var active = _adapter is null ? null : DnsServices.Of(_adapter.V4);
        foreach (var row in Services)
        {
            row.IsActive = _adapter is not null && (row.Service is null ? _adapter.V4.Count == 0 : row.Service == active);
        }

        OnPropertyChanged(nameof(AdapterText));
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    private async Task TestDnsAsync()
    {
        _isTestingDns = true;
        TestDnsCommand.NotifyCanExecuteChanged();
        DnsMessage = null;
        try
        {
            foreach (var row in Services)
            {
                row.IsFastest = false;
                var address = row.Service?.V4[0] ?? _probe.FindGateway();
                if (address is null)
                {
                    continue;
                }

                row.IsTesting = true;
                row.Milliseconds = (await _probe.DnsAsync(row.Name, address, LatencyTargets.DnsTestNames)).Average;
                row.IsTesting = false;
            }

            var best = Services.Where(r => r.Milliseconds is not null).MinBy(r => r.Milliseconds);
            if (best is null)
            {
                DnsMessage = "No server answered. Your network may block them.";
                return;
            }

            best.IsFastest = true;
            DnsMessage = $"{best.Name} answers fastest here. DNS makes pages and launchers start faster; it does not change the ping in a game.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DnsMessage = "The test did not work: " + PlainError.Explain(ex);
        }
        finally
        {
            _isTestingDns = false;
            foreach (var row in Services)
            {
                row.IsTesting = false;
            }

            TestDnsCommand.NotifyCanExecuteChanged();
        }
    }

    private async Task UseAsync(DnsService? service)
    {
        if (_adapter is null)
        {
            DnsMessage = "This PC is not connected.";
            return;
        }

        if (NeedsAdmin)
        {
            DnsMessage = "Changing DNS needs administrator rights.";
            return;
        }

        // Servers typed in by hand are remembered, so they can come back.
        if (_adapter.V4.Count > 0 && DnsServices.Of(_adapter.V4) is null)
        {
            var before = _adapter;
            _backup.Update(b => (b.Adapter, b.V4, b.V6) = (before.Name, [.. before.V4], [.. before.V6]));
        }

        var from = _adapter;
        var error = await _dns.SetAsync(from.Name, service?.V4 ?? [], from.HasV6 || from.V6.Count > 0 ? service?.V6 ?? [] : null);
        if (error is null && !Demo.DemoMode.IsOn)
        {
            _ledger?.NoteDns(from, service?.V4 ?? []);
        }

        await ReadAsync();
        DnsMessage = error ?? (service is null ? "Your router decides again." : $"{service.Name} is in use.");
    }

    private async Task UndoAsync()
    {
        var before = _backup.Current;
        var from = _adapter;
        var error = await _dns.SetAsync(before.Adapter, before.V4, _adapter is { HasV6: true } ? before.V6 : null);
        if (error is null && from is not null && !Demo.DemoMode.IsOn)
        {
            _ledger?.NoteDns(from, before.V4);
        }

        await ReadAsync();
        DnsMessage = error ?? "Your own servers are back.";
    }

    private void ShowTraffic()
    {
        if (!_isShown)
        {
            return;
        }

        DownMost = Math.Max(DownMost, DownGraph * 1.15);
        var most = Math.Max(1, _traffic.Apps.Select(a => a.DownPerSecond + a.UpPerSecond).DefaultIfEmpty(0).Max());
        var rows = _traffic.Apps.Select(a => new TrafficRow(a.Name, Rate(a.DownPerSecond), Rate(a.UpPerSecond), Core.Formatting.ByteFormatter.Format(a.Total), (a.DownPerSecond + a.UpPerSecond) / most * 100)).ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i < Traffic.Count)
            {
                Traffic[i] = rows[i];
            }
            else
            {
                Traffic.Add(rows[i]);
            }
        }

        while (Traffic.Count > rows.Count)
        {
            Traffic.RemoveAt(Traffic.Count - 1);
        }

        foreach (var name in new[] { nameof(HasTraffic), nameof(TrafficNote), nameof(DownText), nameof(UpText), nameof(DownMost), nameof(DownGraph) })
        {
            OnPropertyChanged(name);
        }
    }
}
