using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Runs work item list filters for other modules' background work (see <see cref="IWorkItemFinder"/>).</summary>
internal sealed class WorkItemFinder(ServiceDeskDbContext db, TimeProvider timeProvider) : IWorkItemFinder
{
    public string? Validate(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return WorkItemFilter.TryParse(filter, timeProvider.GetUtcNow(), WorkItemFilter.OperationalFields, out _, out var error) ? null : error;
    }

    public async Task<IReadOnlyList<WorkItemMatch>> FindAsync(
        IReadOnlyCollection<string> typeKeys, string filter, int limit, Guid? onlyId, WorkItemMatch? after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKeys);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        // Filters were checked when saved; one that no longer translates (a field was unmapped) fails loudly here.
        if (!WorkItemFilter.TryParse(filter, timeProvider.GetUtcNow(), WorkItemFilter.OperationalFields, out var predicate, out var error))
        {
            throw new ArgumentException($"The filter can't be used: {error}", nameof(filter));
        }

        var items = db.WorkItems.AsNoTracking().Where(w => typeKeys.Contains(w.TypeKey)).Where(predicate!);
        if (onlyId is { } id)
        {
            items = items.Where(w => w.Id == id);
        }

        if (after is { } cursor)
        {
            items = items.Where(w => w.UpdatedAt > cursor.UpdatedAt || (w.UpdatedAt == cursor.UpdatedAt && w.Id.CompareTo(cursor.Id) > 0));
        }

        return await items
            .OrderBy(w => w.UpdatedAt).ThenBy(w => w.Id)
            .Take(limit)
            .Select(w => new WorkItemMatch(w.Id, w.UpdatedAt))
            .ToListAsync(cancellationToken);
    }
}
