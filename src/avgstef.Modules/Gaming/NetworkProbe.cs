using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using avgstef.Core.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>
/// Latency checks for online games: ICMP ping, TCP connect time to regional data centres (works where ping is
/// blocked) and DNS lookup speed. Only small test packets are sent; nothing on the PC is changed.
/// </summary>
public sealed class NetworkProbe : INetworkProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(150);

    private readonly ILogger<NetworkProbe> _logger;

    public NetworkProbe(ILogger<NetworkProbe> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<LatencyResult> PingAsync(string name, string host, int count, CancellationToken cancellationToken = default)
    {
        var address = await ResolveAsync(host, cancellationToken).ConfigureAwait(false);
        if (address is null)
        {
            return new LatencyResult(name, [], $"{host} could not be found.");
        }

        var samples = new List<double?>();
        using var ping = new Ping();
        for (var i = 0; i < Math.Clamp(count, 1, 100); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(address, Timeout, null, null, cancellationToken).ConfigureAwait(false);
                samples.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
            }
            catch (PingException ex)
            {
                _logger.LogDebug(ex, "Ping to {Host} failed", host);
                samples.Add(null);
            }

            await Task.Delay(Gap, cancellationToken).ConfigureAwait(false);
        }

        return new LatencyResult(name, samples);
    }

    public async Task<LatencyResult> ConnectAsync(LatencyTarget target, int count, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var address = await ResolveAsync(target.Host, cancellationToken).ConfigureAwait(false);
        if (address is null)
        {
            return new LatencyResult(target.Name, [], "The server name could not be found (check your connection or DNS).");
        }

        var samples = new List<double?>();
        for (var i = 0; i < Math.Clamp(count, 1, 50); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            var watch = Stopwatch.StartNew();
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, target.Port), timeout.Token).ConfigureAwait(false);
                samples.Add(Math.Round(watch.Elapsed.TotalMilliseconds, 1));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                samples.Add(null);
            }
            catch (SocketException ex)
            {
                _logger.LogDebug(ex, "Connect to {Host} failed", target.Host);
                samples.Add(null);
            }

            await Task.Delay(Gap, cancellationToken).ConfigureAwait(false);
        }

        return new LatencyResult(target.Name, samples);
    }

    public async Task<LatencyResult> DnsAsync(string name, string serverAddress, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
    {
        if (!IPAddress.TryParse(serverAddress, out var server))
        {
            return new LatencyResult(name, [], "Not an IP address.");
        }

        var samples = new List<double?>();
        using var udp = new UdpClient(server.AddressFamily);
        udp.Connect(new IPEndPoint(server, 53));
        foreach (var host in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
            var query = DnsPacket.BuildQuery(id, host);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            var watch = Stopwatch.StartNew();
            try
            {
                await udp.SendAsync(query, timeout.Token).ConfigureAwait(false);
                while (true)
                {
                    var reply = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                    if (DnsPacket.IsResponseTo(reply.Buffer, id))
                    {
                        samples.Add(Math.Round(watch.Elapsed.TotalMilliseconds, 1));
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                samples.Add(null);
            }
            catch (SocketException ex)
            {
                _logger.LogDebug(ex, "DNS query to {Server} failed", serverAddress);
                samples.Add(null);
            }
        }

        return new LatencyResult(name, samples);
    }

    public string? FindGateway()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                ?.ToString();
        }
        catch (NetworkInformationException ex)
        {
            _logger.LogDebug(ex, "Could not read the default gateway");
            return null;
        }
    }

    private async Task<IPAddress?> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            return literal;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "Could not resolve {Host}", host);
            return null;
        }
    }
}

/// <summary>Minimal DNS wire format: an A-record query and a check that a reply belongs to it.</summary>
public static class DnsPacket
{
    public static byte[] BuildQuery(ushort id, string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var labels = host.TrimEnd('.').Split('.');
        if (labels.Any(l => l.Length is 0 or > 63) || host.Length > 253)
        {
            throw new ArgumentException("Not a valid host name.", nameof(host));
        }

        var packet = new List<byte>(32 + host.Length);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header, id);
        BinaryPrimitives.WriteUInt16BigEndian(header[2..], 0x0100); // standard query, recursion desired
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], 1);      // one question
        packet.AddRange(header.ToArray());
        foreach (var label in labels)
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            packet.Add((byte)bytes.Length);
            packet.AddRange(bytes);
        }

        packet.AddRange([0, 0, 1, 0, 1]); // root, type A, class IN
        return packet.ToArray();
    }

    public static bool IsResponseTo(byte[] reply, ushort id)
        => reply.Length >= 12
           && BinaryPrimitives.ReadUInt16BigEndian(reply) == id
           && (reply[2] & 0x80) != 0; // QR bit: this is a response
}
