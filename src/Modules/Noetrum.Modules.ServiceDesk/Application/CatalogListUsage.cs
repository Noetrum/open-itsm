using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Data;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Catalog questions that take their options from a value list.</summary>
internal sealed class CatalogListUsage(ServiceDeskDbContext db) : IValueListUsage
{
    public async Task<IReadOnlyList<string>> GetUsagesAsync(string listKey, CancellationToken cancellationToken)
    {
        // Questions are stored as JSON; the catalog is capped at a few hundred items, so they're searched here.
        var items = await db.CatalogItems.AsNoTracking().Select(c => new { c.Key, c.Questions }).ToListAsync(cancellationToken);
        return [.. items.Where(c => c.Questions.Any(q => q.ListKey == listKey)).Select(c => $"catalog item {c.Key}")];
    }
}
