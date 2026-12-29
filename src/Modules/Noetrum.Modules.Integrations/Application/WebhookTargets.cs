using System.Net;
using System.Net.Sockets;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Where webhooks may be sent. Private, loopback, link-local (including cloud metadata at 169.254.169.254),
/// carrier-grade NAT, multicast and reserved addresses are blocked unless an operator allows a range, which
/// stops webhooks being used to reach internal services. The check runs on the address actually connected to,
/// so DNS tricks (rebinding, a public name resolving to a private address) don't get around it.
/// </summary>
public static class WebhookTargets
{
    private static readonly IPNetwork[] Blocked =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/4"),
        IPNetwork.Parse("240.0.0.0/4"),

        // The unspecified and loopback addresses, and the old form that embeds an IPv4 address (::10.0.0.1).
        IPNetwork.Parse("::/96"),
        IPNetwork.Parse("64:ff9b::/96"),
        IPNetwork.Parse("100::/64"),

        // Teredo and 6to4 embed IPv4 addresses, private ones included.
        IPNetwork.Parse("2001::/32"),
        IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("64:ff9b:1::/48"),
        IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("3fff::/20"),
        IPNetwork.Parse("5f00::/16"),
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10"),
        IPNetwork.Parse("fec0::/10"),
        IPNetwork.Parse("ff00::/8"),
    ];

    /// <summary>True when a webhook may connect to <paramref name="address"/>.</summary>
    public static bool IsAllowed(IPAddress address, IReadOnlyList<IPNetwork> allowedPrivateNetworks)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(allowedPrivateNetworks);

        // IPv4-mapped IPv6 (::ffff:10.0.0.1) is checked as the IPv4 address it is.
        var canonical = AllowListRules.Canonical(address);
        if (canonical.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
        {
            return false;
        }

        return !Blocked.Any(n => n.Contains(canonical)) || allowedPrivateNetworks.Any(n => n.Contains(canonical));
    }

    public static IReadOnlyList<IPNetwork> ParseNetworks(IEnumerable<string> networks) =>
        [.. networks.Select(n => IPNetwork.Parse(n.Trim()))];

    /// <summary>Checks a webhook URL when it's saved. Addresses are checked again on every connection.</summary>
    public static bool TryValidateUrl(string? input, bool allowInsecure, IReadOnlyList<IPNetwork> allowedPrivateNetworks, out string url, out string error)
    {
        url = input?.Trim() ?? string.Empty;
        error = string.Empty;
        if (url.Length is 0 or > Domain.WebhookSubscription.UrlMaxLength || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            error = $"Give an absolute URL of at most {Domain.WebhookSubscription.UrlMaxLength} characters.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !(allowInsecure && uri.Scheme == Uri.UriSchemeHttp))
        {
            error = "Webhook URLs must use https.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "Webhook URLs can't contain credentials or a fragment. Authenticate receivers with the signature instead.";
            return false;
        }

        if (IPAddress.TryParse(uri.IdnHost, out var literal) && !IsAllowed(literal, allowedPrivateNetworks))
        {
            error = "This address is private or reserved. An operator can allow internal ranges with Integrations:Webhooks:AllowedPrivateNetworks.";
            return false;
        }

        // "localhost." is the same name, written in full.
        var host = uri.IdnHost.TrimEnd('.');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            error = "Webhooks can't target localhost.";
            return false;
        }

        url = uri.AbsoluteUri;
        return true;
    }
}
