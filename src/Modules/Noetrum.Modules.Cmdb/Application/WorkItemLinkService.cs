using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Which configuration items work items are about. Endpoints require <c>cmdb.read</c>; ServiceDesk then decides
/// about the work item: reading links needs read access to it, changing them needs <c>workitems.update</c> on it.
/// Items the caller can't reach are reported as not found, so their existence isn't revealed.
/// </summary>
public sealed partial class WorkItemLinkService(
    CmdbDbContext db,
    IWorkItemVisibility workItems,
    ICurrentPerson currentPerson,
    ISystemSettings settings,
    TimeProvider timeProvider,
    ILogger<WorkItemLinkService> logger)
{
    public async Task<IReadOnlyList<ConfigurationItemSummaryDto>?> ListForWorkItemAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanReadAsync(workItemId, cancellationToken))
        {
            return null;
        }

        // Bounded by the highest limit, not the current one: lowering the limit mustn't hide links that already exist.
        return await db.WorkItemLinks.AsNoTracking()
            .Where(l => l.WorkItemId == workItemId)
            .Join(db.Items, l => l.ItemId, i => i.Id, (_, i) => i)
            .OrderBy(i => i.Name)
            .Take(CmdbOptions.HighestMaxLinksPerWorkItem)
            .Select(i => new ConfigurationItemSummaryDto(i.Id, i.TypeKey, i.Name, i.Status, i.UpdatedAt, i.LastSeenAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Work items linked to the configuration item, among those the caller may read. Null when the item doesn't exist.</summary>
    public async Task<IReadOnlyList<LinkedWorkItemDto>?> ListForItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        if (!await db.Items.AnyAsync(i => i.Id == itemId, cancellationToken))
        {
            return null;
        }

        // Bounded: a CI linked to thousands of tickets shows the most recent links.
        var ids = await db.WorkItemLinks.AsNoTracking()
            .Where(l => l.ItemId == itemId)
            .OrderByDescending(l => l.Id)
            .Take(500)
            .Select(l => l.WorkItemId)
            .ToListAsync(cancellationToken);
        var readable = await workItems.GetReadableAsync(ids, cancellationToken);
        return [.. readable.Select(w => new LinkedWorkItemDto(w.Id, w.Number, w.TypeKey, w.Title, w.Status, w.StateCategory))];
    }

    public async Task<CmdbResult<ConfigurationItemSummaryDto>> LinkAsync(Guid workItemId, Guid itemId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanUpdateAsync(workItemId, cancellationToken))
        {
            return CmdbError.Of(CmdbErrorKind.NotFound, "Work item not found.");
        }

        var item = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null)
        {
            return CmdbError.NotFound;
        }

        var summary = new ConfigurationItemSummaryDto(item.Id, item.TypeKey, item.Name, item.Status, item.UpdatedAt, item.LastSeenAt);
        if (await db.WorkItemLinks.AnyAsync(l => l.WorkItemId == workItemId && l.ItemId == itemId, cancellationToken))
        {
            return summary;
        }

        if (item.Status == CiStatus.Retired)
        {
            return CmdbError.Conflict("Retired items can't be linked to work items.");
        }

        var max = await settings.GetAsync(CmdbSettings.MaxLinksPerWorkItem, cancellationToken);
        if (await db.WorkItemLinks.CountAsync(l => l.WorkItemId == workItemId, cancellationToken) >= max)
        {
            return CmdbError.Conflict($"A work item can be linked to at most {max} configuration items. Remove some first.");
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } person)
        {
            return CmdbError.Forbidden("The caller has no person record.");
        }

        var now = timeProvider.GetUtcNow();
        db.WorkItemLinks.Add(new WorkItemLink(OrderedIds.Next(now), workItemId, itemId, person.Id, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Linked concurrently: the outcome is the same.
            db.ChangeTracker.Clear();
        }

        LogLinked(logger, workItemId, itemId);
        return summary;
    }

    /// <summary>Removes the link. Not found when the caller can't edit the work item; succeeds when there was no link.</summary>
    public async Task<bool> UnlinkAsync(Guid workItemId, Guid itemId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanUpdateAsync(workItemId, cancellationToken))
        {
            return false;
        }

        if (await db.WorkItemLinks.SingleOrDefaultAsync(l => l.WorkItemId == workItemId && l.ItemId == itemId, cancellationToken) is { } link)
        {
            db.WorkItemLinks.Remove(link);
            await db.SaveChangesAsync(cancellationToken);
            LogUnlinked(logger, workItemId, itemId);
        }

        return true;
    }

    [LoggerMessage(EventId = 12010, Level = LogLevel.Information, Message = "Linked work item {WorkItemId} to configuration item {ItemId}")]
    private static partial void LogLinked(ILogger logger, Guid workItemId, Guid itemId);

    [LoggerMessage(EventId = 12011, Level = LogLevel.Information, Message = "Unlinked work item {WorkItemId} from configuration item {ItemId}")]
    private static partial void LogUnlinked(ILogger logger, Guid workItemId, Guid itemId);
}
