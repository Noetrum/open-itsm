using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Registered, enabled integration clients from the database. Scoped and memoized per request, so the network
/// check, rate limiter and permission resolver share one lookup.
/// </summary>
internal sealed class DatabaseServiceClientSource(IntegrationsDbContext db) : IServiceClientSource
{
    private readonly Dictionary<string, ServiceClient?> _found = new(StringComparer.Ordinal);

    public async ValueTask<ServiceClient?> FindAsync(string clientId, CancellationToken cancellationToken)
    {
        if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _))
        {
            return null;
        }

        if (_found.TryGetValue(normalized, out var cached))
        {
            return cached;
        }

        var client = await db.Clients.AsNoTracking()
            .Where(c => c.ClientId == normalized && c.IsEnabled)
            .Select(c => new ServiceClient(c.ClientId, c.Name, c.Permissions, c.RateLimitPerMinute))
            .SingleOrDefaultAsync(cancellationToken);
        _found[normalized] = client;
        return client;
    }
}
