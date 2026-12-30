using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Noetrum.Connectors.Agent;

internal sealed record Adapter(string Name, string MacAddress, IReadOnlyList<IPAddress> Addresses);

/// <param name="Address">The device's address towards Noetrum; null when it can't be told.</param>
internal sealed record LocalNetwork(IPAddress? Address, IReadOnlyList<Adapter> Adapters)
{
    public static async Task<LocalNetwork> ReadAsync(Uri server, CancellationToken cancellationToken)
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => new Adapter(
                n.Name,
                string.Join(':', n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture))),
                [.. n.GetIPProperties().UnicastAddresses.Select(a => a.Address)]))
            .ToList();
        return new LocalNetwork(await AddressTowardsAsync(server, cancellationToken), adapters);
    }

    /// <summary>
    /// The address of an adapter's own. Laptops move between wired and wireless, so the one reported before is kept while it's there.
    /// Tunnels and virtual adapters have addresses that identify nothing.
    /// </summary>
    public string? MacAddress(string? before)
    {
        var real = Adapters.Where(a => DeviceKeys.IsIdentifyingMac(a.MacAddress)).OrderBy(a => a.Name, StringComparer.Ordinal).ToList();
        return (real.Find(a => a.MacAddress == before) ?? real.Find(a => a.Addresses.Contains(Address)) ?? real.FirstOrDefault())?.MacAddress;
    }

    /// <summary>Connecting a UDP socket sends nothing: it only makes the system choose a route.</summary>
    private static async Task<IPAddress?> AddressTowardsAsync(Uri server, CancellationToken cancellationToken)
    {
        try
        {
            using var socket = new Socket(SocketType.Dgram, ProtocolType.Udp);
            await socket.ConnectAsync(server.DnsSafeHost, server.Port, cancellationToken);
            var address = (socket.LocalEndPoint as IPEndPoint)?.Address;
            return address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
        }
        catch (SocketException)
        {
            // Behind a proxy the server's name may not resolve here.
            return null;
        }
    }
}
