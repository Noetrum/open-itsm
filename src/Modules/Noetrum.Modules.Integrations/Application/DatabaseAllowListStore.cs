using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Application;

internal sealed class DatabaseAllowListStore(IntegrationsDbContext db, ILogger<DatabaseAllowListStore> logger) : IAllowListStore
{
    public async Task<AllowListSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var origins = await db.AllowedOrigins.AsNoTracking().Select(o => o.Origin).ToListAsync(cancellationToken);
        var networks = await db.AllowedNetworks.AsNoTracking().Select(n => new { n.ClientId, n.Network }).ToListAsync(cancellationToken);

        var parsed = new List<KeyValuePair<string, IPNetwork>>(networks.Count);
        foreach (var row in networks)
        {
            // Rows are validated on write; skipping a corrupt one only ever denies more.
            if (IPNetwork.TryParse(row.Network, out var network))
            {
                parsed.Add(new(row.ClientId, network));
            }
            else
            {
                Log.InvalidStoredNetwork(logger, row.ClientId, row.Network);
            }
        }

        Log.AllowListsLoaded(logger, origins.Count, parsed.Count);
        return new AllowListSnapshot(origins, parsed);
    }
}
