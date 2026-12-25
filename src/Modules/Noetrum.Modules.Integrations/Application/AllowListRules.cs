using System.Net;
using System.Net.Sockets;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>Parses and canonicalizes allow-list input so stored values compare exactly.</summary>
public static class AllowListRules
{
    /// <summary>
    /// Canonical origin (<c>scheme://host[:port]</c>, lowercase, punycode host, default port omitted). HTTPS
    /// only, unless <paramref name="allowInsecureLoopback"/> permits <c>http</c> for loopback hosts.
    /// Wildcards, paths, queries, fragments and credentials are rejected.
    /// </summary>
    public static bool TryNormalizeOrigin(string? input, bool allowInsecureLoopback, out string origin, out string error)
    {
        origin = string.Empty;
        var value = input?.Trim() ?? string.Empty;

        if (value.Length == 0)
        {
            error = "Origin is required.";
            return false;
        }

        if (value.Contains('*', StringComparison.Ordinal))
        {
            error = "Wildcards aren't allowed; list each origin exactly.";
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || uri.Host.Length == 0)
        {
            error = "Origin must be an absolute URL such as https://portal.example.com.";
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !(allowInsecureLoopback && uri.IsLoopback))
        {
            error = "Origin must use https.";
            return false;
        }

        if (uri.UserInfo.Length > 0 || uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0 || value.EndsWith('?') || value.EndsWith('#'))
        {
            error = "Origin is scheme, host and optional port only: no path, query, fragment or credentials.";
            return false;
        }

        var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
        origin = $"{uri.Scheme}://{host.ToLowerInvariant()}{(uri.IsDefaultPort ? string.Empty : $":{uri.Port}")}";
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Canonical network in CIDR notation. A bare address means that single address (/32 or /128).
    /// Addresses with bits set beyond the prefix are rejected, with the intended network suggested.
    /// </summary>
    public static bool TryNormalizeNetwork(string? input, out IPNetwork network, out string error)
    {
        network = default;
        var value = input?.Trim() ?? string.Empty;
        var slash = value.IndexOf('/', StringComparison.Ordinal);
        var addressPart = slash < 0 ? value : value[..slash];

        if (!IPAddress.TryParse(addressPart, out var address) || addressPart.Contains('%', StringComparison.Ordinal))
        {
            error = "Network must be an IP address or CIDR range, such as 203.0.113.0/24 or 2001:db8::/48.";
            return false;
        }

        // IPAddress.TryParse accepts legacy shorthand ("10.1" is 10.0.0.1, "010.0.0.1" may be octal).
        // An admin typing those almost certainly meant something else, so require the plain dotted quad.
        if (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != addressPart)
        {
            error = $"Write IPv4 addresses as four decimal numbers, such as 203.0.113.0 (got '{addressPart}').";
            return false;
        }

        address = Canonical(address);
        var maxPrefix = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var prefix = maxPrefix;
        if (slash >= 0 && (!int.TryParse(value.AsSpan(slash + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out prefix) || prefix > maxPrefix))
        {
            error = $"Prefix length must be 0-{maxPrefix}.";
            return false;
        }

        var masked = Mask(address, prefix);
        if (!masked.Equals(address))
        {
            error = $"{value} has host bits set; did you mean {masked}/{prefix}?";
            return false;
        }

        network = new IPNetwork(masked, prefix);
        error = string.Empty;
        return true;
    }

    /// <summary>Client ids are opaque strings; GUIDs (Entra application ids) are lowercased so either spelling matches.</summary>
    public static bool TryNormalizeClientId(string? input, out string clientId, out string error)
    {
        clientId = input?.Trim() ?? string.Empty;
        if (clientId.Length is 0 or > Domain.AllowedNetwork.ClientIdMaxLength || clientId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            error = $"Client id is required: 1-{Domain.AllowedNetwork.ClientIdMaxLength} characters, no spaces.";
            return false;
        }

        if (Guid.TryParse(clientId, out var guid))
        {
            clientId = guid.ToString("D");
        }

        error = string.Empty;
        return true;
    }

    /// <summary>IPv4 clients often appear as IPv4-mapped IPv6 (<c>::ffff:203.0.113.7</c>) on dual-stack sockets.</summary>
    public static IPAddress Canonical(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static IPAddress Mask(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
        {
            var bits = Math.Clamp(prefix - (i * 8), 0, 8);
            bytes[i] &= (byte)(0xFF << (8 - bits));
        }

        return new IPAddress(bytes);
    }
}
