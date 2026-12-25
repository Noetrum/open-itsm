using System.Net;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>An immutable view of both allow lists, cached per API instance.</summary>
public sealed class AllowListSnapshot
{
    private readonly HashSet<string> _origins;
    private readonly Dictionary<string, IPNetwork[]> _networks;

    public AllowListSnapshot(IEnumerable<string> origins, IEnumerable<KeyValuePair<string, IPNetwork>> clientNetworks)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(clientNetworks);

        _origins = new HashSet<string>(origins, StringComparer.Ordinal);
        _networks = clientNetworks
            .GroupBy(n => n.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(n => n.Value).ToArray(), StringComparer.Ordinal);
    }

    public static AllowListSnapshot Empty { get; } = new([], []);

    /// <summary>Exact match against the canonical origins; browsers send origins in canonical form.</summary>
    public bool IsOriginAllowed(string origin) => _origins.Contains(origin);

    /// <summary>Deny by default: a client with no ranges is allowed from nowhere.</summary>
    public bool IsClientAllowed(string clientId, IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _) || !_networks.TryGetValue(normalized, out var networks))
        {
            return false;
        }

        var canonical = AllowListRules.Canonical(address);
        return networks.Any(n => n.Contains(canonical));
    }
}

/// <summary>Where the allow lists come from. The database in production; tests can substitute their own.</summary>
public interface IAllowListStore
{
    Task<AllowListSnapshot> LoadAsync(CancellationToken cancellationToken);
}
