using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using avgstef.Core.Gaming;
using avgstef.Core.Software;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.Gaming;

/// <summary>Reads the DNS servers of the active adapter and changes them with netsh from System32.</summary>
public sealed class WindowsDnsSwitcher(IProcessRunner runner) : IDnsSwitcher
{
    private readonly IProcessRunner _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public AdapterDns? Read()
    {
        try
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Adapter: n, Properties: n.GetIPProperties()))
                .Where(n => n.Properties.GatewayAddresses.Any(g => g.Address is { AddressFamily: AddressFamily.InterNetwork } a && !a.Equals(System.Net.IPAddress.Any)))
                .OrderByDescending(n => n.Adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211)
                .FirstOrDefault();
            if (adapter.Adapter is null)
            {
                return null;
            }

            var v6 = adapter.Properties.UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal && !a.Address.IsIPv6UniqueLocal);
            return new AdapterDns(adapter.Adapter.Name, Chosen("Tcpip", adapter.Adapter.Id), Chosen("Tcpip6", adapter.Adapter.Id), v6, adapter.Properties.DnsAddresses.Select(a => a.ToString()).ToList());
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    public async Task<string?> SetAsync(string adapter, IReadOnlyList<string> v4, IReadOnlyList<string>? v6, CancellationToken cancellationToken = default)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var commands = DnsCommands.Build(adapter, v4, v6: false).Concat(v6 is null ? [] : DnsCommands.Build(adapter, v6, v6: true));
        try
        {
            foreach (var command in commands)
            {
                var result = await _runner.RunAsync(Path.Combine(system, "netsh.exe"), command, null, cancellationToken).ConfigureAwait(false);
                if (result.ExitCode != 0)
                {
                    return string.IsNullOrWhiteSpace(result.Output) ? $"Windows did not accept it (code {result.ExitCode})." : result.Output.Trim();
                }
            }

            await _runner.RunAsync(Path.Combine(system, "ipconfig.exe"), ["/flushdns"], null, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return ex.Message;
        }
    }

    /// <summary>Addresses entered by hand; those from the router are kept elsewhere.</summary>
    private static List<string> Chosen(string protocol, string id)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{protocol}\Parameters\Interfaces\{id}");
        return ((key?.GetValue("NameServer") as string) ?? string.Empty).Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
}
