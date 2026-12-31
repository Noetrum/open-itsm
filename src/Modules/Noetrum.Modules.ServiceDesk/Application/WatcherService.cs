using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Who follows a work item. Who may do what:
/// <list type="bullet">
/// <item>Anyone who can read an item may follow it, and stop.</item>
/// <item><c>workitems.read_internal</c> on the item shows who else follows it.</item>
/// <item><c>workitems.manage_watchers</c> on the item adds and removes others, but only people who can read it themselves.</item>
/// </list>
/// </summary>
public sealed partial class WatcherService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    IPersonPermissions permissions,
    TimeProvider timeProvider,
    ILogger<WatcherService> logger) : IWorkItemWatchers
{
    public async Task<WorkItemResult<WatchersDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        return item is null ? WorkItemError.NotFound : await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<WorkItemResult<WatchersDto>> WatchAsync(Guid id, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me || !await IsActivePersonAsync(me, cancellationToken))
        {
            return WorkItemError.Forbidden("Only people can follow work items.");
        }

        return await AddCoreAsync(item, me, me, cancellationToken) is { } error ? error : await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<WorkItemResult<WatchersDto>> StopWatchingAsync(Guid id, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is { } me)
        {
            await RemoveCoreAsync(id, me, cancellationToken);
        }

        return await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<WorkItemResult<WatchersDto>> AddAsync(Guid id, Guid personId, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsManageWatchers, item))
        {
            LogDenied(logger, "add", id);
            return WorkItemError.Forbidden("You may view this work item but not choose who else follows it.");
        }

        if (!await IsActivePersonAsync(personId, cancellationToken))
        {
            return WorkItemError.Invalid("personId", "Choose an active person.");
        }

        if (!(await ReadersAsync(item, [personId], cancellationToken)).Any())
        {
            return WorkItemError.Invalid("personId", "This person can't open the work item, so they can't follow it. Someone who never signed in may need to do that once first.");
        }

        return await AddCoreAsync(item, personId, me, cancellationToken) is { } error ? error : await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<WorkItemResult<WatchersDto>> RemoveAsync(Guid id, Guid personId, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsManageWatchers, item))
        {
            LogDenied(logger, "remove", id);
            return WorkItemError.Forbidden("You may view this work item but not choose who else follows it.");
        }

        await RemoveCoreAsync(id, personId, cancellationToken);
        return await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<IReadOnlyList<WatcherSnapshot>> GetReadersAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        var people = await db.Watchers.AsNoTracking().Where(w => w.WorkItemId == workItemId).OrderBy(w => w.Id).Select(w => w.PersonId).ToListAsync(cancellationToken);
        return people.Count > 0 && await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == workItemId, cancellationToken) is { } item
            ? await ReadersAsync(item, people, cancellationToken)
            : [];
    }

    private async Task<IReadOnlyList<WatcherSnapshot>> ReadersAsync(WorkItem item, IReadOnlyCollection<Guid> people, CancellationToken cancellationToken)
    {
        var access = await permissions.GetAsync(people, cancellationToken);
        return
        [
            .. people
                .Where(access.ContainsKey)
                .Select(id => new Actor(id, access[id].GroupIds, access[id].Permissions))
                .Where(a => WorkItemAccess.Allows(a, CorePermissions.WorkItemsRead, item))
                .Select(a => new WatcherSnapshot(a.PersonId!.Value, WorkItemAccess.Allows(a, CorePermissions.WorkItemsReadInternal, item))),
        ];
    }

    private async Task<(Actor Actor, WorkItem? Item)> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        return (actor, item);
    }

    private async Task<bool> IsActivePersonAsync(Guid id, CancellationToken cancellationToken) =>
        (await directory.GetPeopleAsync([id], cancellationToken)).GetValueOrDefault(id) is { IsActive: true, Kind: PersonKind.Person };

    /// <summary>Adds someone, or does nothing when they already follow the item.</summary>
    private async Task<WorkItemError?> AddCoreAsync(WorkItem item, Guid personId, Guid addedBy, CancellationToken cancellationToken)
    {
        if (await db.Watchers.AnyAsync(w => w.WorkItemId == item.Id && w.PersonId == personId, cancellationToken))
        {
            return null;
        }

        if (await db.Watchers.CountAsync(w => w.WorkItemId == item.Id, cancellationToken) >= Watcher.MaxPerItem)
        {
            return WorkItemError.Conflict($"At most {Watcher.MaxPerItem} people can follow a work item.");
        }

        var now = timeProvider.GetUtcNow();
        db.Watchers.Add(new Watcher(OrderedIds.Next(now), item.Id, personId, addedBy, now));
        if (personId != addedBy)
        {
            db.EnqueueEvent(WorkItemEvents.WatcherAdded, new WorkItemEvents.WatcherAddedPayload(item.Id, personId, addedBy), now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Added by another request at the same moment, which is just as good.
            db.ChangeTracker.Clear();
            return null;
        }

        LogAdded(logger, personId, item.Id);
        return null;
    }

    private async Task RemoveCoreAsync(Guid id, Guid personId, CancellationToken cancellationToken)
    {
        if (await db.Watchers.SingleOrDefaultAsync(w => w.WorkItemId == id && w.PersonId == personId, cancellationToken) is not { } watcher)
        {
            return;
        }

        db.Watchers.Remove(watcher);
        await db.SaveChangesAsync(cancellationToken);
        LogRemoved(logger, personId, id);
    }

    private async Task<WatchersDto> ToDtoAsync(Actor actor, WorkItem item, CancellationToken cancellationToken)
    {
        var ids = await db.Watchers.AsNoTracking().Where(w => w.WorkItemId == item.Id).Select(w => w.PersonId).ToListAsync(cancellationToken);
        var watching = actor.PersonId is { } me && ids.Contains(me);
        var canManage = actor.PersonId is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsManageWatchers, item);
        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item))
        {
            return new WatchersDto(watching, null, canManage);
        }

        var people = await directory.GetPeopleAsync(ids, cancellationToken);
        return new WatchersDto(
            watching,
            [.. ids.Select(id => new PersonRefDto(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person")).OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)],
            canManage);
    }

    [LoggerMessage(EventId = 4210, Level = LogLevel.Information, Message = "Person {PersonId} now watches work item {WorkItemId}")]
    private static partial void LogAdded(ILogger logger, Guid personId, Guid workItemId);

    [LoggerMessage(EventId = 4211, Level = LogLevel.Information, Message = "Person {PersonId} no longer watches work item {WorkItemId}")]
    private static partial void LogRemoved(ILogger logger, Guid personId, Guid workItemId);

    [LoggerMessage(EventId = 4212, Level = LogLevel.Warning, Message = "Denied {Action} of a watcher on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, string action, Guid workItemId);
}
