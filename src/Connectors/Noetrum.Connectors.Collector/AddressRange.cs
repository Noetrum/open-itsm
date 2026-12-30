using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Noetrum.Connectors.Collector;

/// <summary>Consecutive addresses, written as <c>10.0.0.0/24</c>, <c>10.0.0.10-10.0.0.20</c> or <c>10.0.0.5</c>. IPv6 works too.</summary>
internal sealed record AddressRange
{
    private readonly bool _isIPv4;
    private readonly UInt128 _first;
    private readonly UInt128 _last;

    /// <summary>A whole IPv4 subnet, whose first and last address don't belong to a device.</summary>
    private readonly bool _isSubnet;

    private AddressRange(IPAddress first, UInt128 last, bool isSubnet) =>
        (_isIPv4, _first, _last, _isSubnet) = (first.AddressFamily == AddressFamily.InterNetwork, ToNumber(first), last, isSubnet);

    /// <summary>How many addresses a scan of the range tries.</summary>
    public UInt128 Count => _last - _first == UInt128.MaxValue ? UInt128.MaxValue : _last - _first + 1 - (_isSubnet ? 2u : 0u);

    public static AddressRange? Parse(string? text)
    {
        text = text?.Trim() ?? string.Empty;
        if (text.Contains('/', StringComparison.Ordinal))
        {
            // Refuses 10.0.0.5/24, which could mean the address or the network; IPNetwork takes it for the network.
            if (!IPNetwork.TryParse(text, out var network) || ParseAddress(text.Split('/')[0]) is not { } start || !start.Equals(network.BaseAddress))
            {
                return null;
            }

            var bits = start.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            var hosts = bits - network.PrefixLength;
            var size = hosts == 128 ? UInt128.MaxValue : (UInt128.One << hosts) - 1;
            return new AddressRange(start, ToNumber(start) + size, bits == 32 && hosts >= 2);
        }

        var ends = text.Split('-');
        if (ends.Length > 2 || ParseAddress(ends[0]) is not { } first || ParseAddress(ends[^1]) is not { } last
            || first.AddressFamily != last.AddressFamily || ToNumber(first) > ToNumber(last))
        {
            return null;
        }

        return new AddressRange(first, ToNumber(last), isSubnet: false);
    }

    public bool Contains(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetwork == _isIPv4 && ToNumber(address) is var number && number >= _first && number <= _last;

    public IEnumerable<IPAddress> Addresses()
    {
        var skip = _isSubnet ? UInt128.One : UInt128.Zero;
        for (var number = _first + skip; number <= _last - skip; number++)
        {
            yield return ToAddress(number);
            if (number == UInt128.MaxValue)
            {
                yield break;
            }
        }
    }

    /// <summary>"10" and "10.1" are addresses to <see cref="IPAddress"/>, but typing errors here.</summary>
    private static IPAddress? ParseAddress(string text) =>
        IPAddress.TryParse(text.Trim(), out var address) && !address.IsIPv4MappedToIPv6
        && (address.AddressFamily != AddressFamily.InterNetwork || text.Count(c => c == '.') == 3)
            ? address
            : null;

    private static UInt128 ToNumber(IPAddress address)
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes.Clear();
        address.TryWriteBytes(address.AddressFamily == AddressFamily.InterNetwork ? bytes[12..] : bytes, out _);
        return BinaryPrimitives.ReadUInt128BigEndian(bytes);
    }

    private IPAddress ToAddress(UInt128 number)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, number);
        return new IPAddress(_isIPv4 ? bytes[12..] : bytes);
    }
}
