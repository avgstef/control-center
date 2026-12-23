using System.Net;
using System.Net.Sockets;

namespace avgstef.Core.Gaming;

/// <summary>A public DNS service with its main and spare addresses.</summary>
public sealed record DnsService(string Name, string Note, IReadOnlyList<string> V4, IReadOnlyList<string> V6);

public static class DnsServices
{
    public static IReadOnlyList<DnsService> All { get; } =
    [
        new("Cloudflare", "Fast, keeps little data", ["1.1.1.1", "1.0.0.1"], ["2606:4700:4700::1111", "2606:4700:4700::1001"]),
        new("Google", "Reliable everywhere", ["8.8.8.8", "8.8.4.4"], ["2001:4860:4860::8888", "2001:4860:4860::8844"]),
        new("Quad9", "Blocks known dangerous sites", ["9.9.9.9", "149.112.112.112"], ["2620:fe::fe", "2620:fe::9"]),
        new("OpenDNS", "By Cisco", ["208.67.222.222", "208.67.220.220"], ["2620:119:35::35", "2620:119:53::53"]),
        new("AdGuard", "Blocks ads and trackers", ["94.140.14.14", "94.140.15.15"], ["2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"]),
    ];

    public static DnsService? Of(IEnumerable<string> addresses) => All.FirstOrDefault(s => s.V4.Concat(s.V6).Intersect(addresses, StringComparer.OrdinalIgnoreCase).Any());
}

/// <summary>DNS of one network adapter. Empty lists mean that the router decides.</summary>
/// <param name="Name">The adapter's name in Windows, for example "Ethernet".</param>
public sealed record AdapterDns(string Name, IReadOnlyList<string> V4, IReadOnlyList<string> V6, bool HasV6, IReadOnlyList<string> InUse);

public interface IDnsSwitcher
{
    /// <summary>The adapter that is connected to the internet, or null.</summary>
    AdapterDns? Read();

    /// <summary>Sets the addresses. Empty lists give the choice back to the router. Returns null on success or a readable error.</summary>
    Task<string?> SetAsync(string adapter, IReadOnlyList<string> v4, IReadOnlyList<string>? v6, CancellationToken cancellationToken = default);
}

/// <summary>The fixed netsh commands behind <see cref="IDnsSwitcher"/>.</summary>
public static class DnsCommands
{
    public static IReadOnlyList<IReadOnlyList<string>> Build(string adapter, IReadOnlyList<string> addresses, bool v6)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adapter);
        ArgumentNullException.ThrowIfNull(addresses);
        var family = v6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        if (addresses.Any(a => !IPAddress.TryParse(a, out var ip) || ip.AddressFamily != family))
        {
            throw new ArgumentException("Not an address of this kind.", nameof(addresses));
        }

        var ip4or6 = v6 ? "ipv6" : "ipv4";
        if (addresses.Count == 0)
        {
            return [["interface", ip4or6, "set", "dnsservers", $"name={adapter}", "source=dhcp"]];
        }

        var commands = new List<IReadOnlyList<string>> { new[] { "interface", ip4or6, "set", "dnsservers", $"name={adapter}", "source=static", $"address={addresses[0]}", "validate=no" } };
        commands.AddRange(addresses.Skip(1).Select((a, i) => new[] { "interface", ip4or6, "add", "dnsservers", $"name={adapter}", $"address={a}", $"index={i + 2}", "validate=no" }));
        return commands;
    }
}

/// <summary>Speed of one program's connection.</summary>
public sealed record AppTraffic(string Name, double DownPerSecond, double UpPerSecond, long Total);
