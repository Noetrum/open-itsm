using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Noetrum.Host;

/// <summary>
/// Reverse proxies whose <c>X-Forwarded-For</c>/<c>X-Forwarded-Proto</c> headers are believed. Empty (the
/// default) believes none, so callers can't spoof their address. Behind a proxy, list it here or every
/// request appears to come from the proxy and per-client network allow lists can't tell callers apart.
/// </summary>
public sealed class ForwardedHeadersSettings : IValidatableObject
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>Proxy addresses (<c>10.0.0.5</c>) or ranges (<c>10.0.0.0/24</c>). Only list ranges that contain nothing but proxies.</summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>How many proxies (hops) to unwind from the right of <c>X-Forwarded-For</c>.</summary>
    [Range(1, 10)]
    public int ForwardLimit { get; set; } = 1;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TrustedProxies
            .Where(entry => !IPAddress.TryParse(entry, out _) && !System.Net.IPNetwork.TryParse(entry, out _))
            .Select(entry => new ValidationResult($"ForwardedHeaders:TrustedProxies entry '{entry}' isn't an IP address or CIDR range.", [nameof(TrustedProxies)]));

    internal ForwardedHeadersOptions ToOptions()
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = ForwardLimit,
        };

        // Replace the loopback defaults: only the configured proxies are trusted.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var entry in TrustedProxies)
        {
            if (IPAddress.TryParse(entry, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(entry));
            }
        }

        return options;
    }
}
