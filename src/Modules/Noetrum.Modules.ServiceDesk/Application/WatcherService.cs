using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Who follows a work item. Who may do what:
/// <list type="bullet">
/// <item>Anyone who can read an item may follow it, and stop.</item>
/// <item><c>workitems.read_internal</c> on the item shows who else follows it.</item>
/// <item><c>workitems.manage_watchers</c> on the item adds and removes others, but only people who can read it themselves,
/// unless the <see cref="ServiceDeskSettings.WatchersWithoutAccess"/> setting is on.</item>
/// <item>Someone who follows an item they can't read may see that they do, and stop.</item>
/// </list>
/// </summary>
public sealed partial class WatcherService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    IPersonPermissions permissions,
    ISystemSettings settings,
    TimeProvider timeProvider,
    ILogger<WatcherService> logger) : IWorkItemWatchers
{
    public async Task<WorkItemResult<WatchersDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var (actor, item) = await ReadAsync(id, cancellationToken);
        if (item is not null)
        {
            return await ToDtoAsync(actor, item, cancellationToken);
        }

        return await FollowsAsync(actor, id, cancellationToken) ? WithoutAccess(watching: true) : WorkItemError.NotFound;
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
        if (item is null && !await FollowsAsync(actor, id, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is { } me)
        {
            await RemoveCoreAsync(id, me, cancellationToken);
        }

        return item is null ? WithoutAccess(watching: false) : await ToDtoAsync(actor, item, cancellationToken);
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

        if ((await ReadersAsync(item, [personId], cancellationToken)).Count == 0 && !await AllowsWithoutAccessAsync(cancellationToken))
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

    public async Task<IReadOnlyList<WatcherSnapshot>> GetRecipientsAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        var watchers = await db.Watchers.AsNoTracking().Where(w => w.WorkItemId == workItemId).OrderBy(w => w.Id).ToListAsync(cancellationToken);
        if (watchers.Count == 0 || await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == workItemId, cancellationToken) is not { } item)
        {
            return [];
        }

        var readers = await ReadersAsync(item, [.. watchers.Select(w => w.PersonId)], cancellationToken);
        var reading = readers.Select(r => r.PersonId).ToHashSet();
        var others = watchers.Where(w => w.WasAddedByOthers && !reading.Contains(w.PersonId)).Select(w => w.PersonId).ToList();
        if (others.Count == 0 || !await AllowsWithoutAccessAsync(cancellationToken))
        {
            return readers;
        }

        var people = await directory.GetPeopleAsync(others, cancellationToken);
        return [.. readers, .. others.Where(id => IsActivePerson(people.GetValueOrDefault(id))).Select(id => new WatcherSnapshot(id, ReadsInternal: false))];
    }

    private async Task<bool> AllowsWithoutAccessAsync(CancellationToken cancellationToken) =>
        await settings.GetAsync(ServiceDeskSettings.WatchersWithoutAccess, cancellationToken) != 0;

    private async Task<bool> FollowsAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        actor.PersonId is { } me && await db.Watchers.AnyAsync(w => w.WorkItemId == id && w.PersonId == me, cancellationToken);

    /// <summary>All that someone who can't read the item gets to know: whether they follow it themselves.</summary>
    private static WatchersDto WithoutAccess(bool watching) => new(watching, null, CanManage: false, CanAddWithoutAccess: false);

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
        IsActivePerson((await directory.GetPeopleAsync([id], cancellationToken)).GetValueOrDefault(id));

    private static bool IsActivePerson(PersonInfo? person) => person is { IsActive: true, Kind: PersonKind.Person };

    /// <summary>Adds someone. When they already follow the item, that only records that someone else chose them.</summary>
    private async Task<WorkItemError?> AddCoreAsync(WorkItem item, Guid personId, Guid addedBy, CancellationToken cancellationToken)
    {
        if (await db.Watchers.SingleOrDefaultAsync(w => w.WorkItemId == item.Id && w.PersonId == personId, cancellationToken) is { } existing)
        {
            if (!existing.WasAddedByOthers && personId != addedBy)
            {
                existing.ChosenBy(addedBy);
                await db.SaveChangesAsync(cancellationToken);
            }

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
        var canAddWithoutAccess = canManage && await AllowsWithoutAccessAsync(cancellationToken);
        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item))
        {
            return new WatchersDto(watching, null, canManage, canAddWithoutAccess);
        }

        var people = await directory.GetPeopleAsync(ids, cancellationToken);
        return new WatchersDto(
            watching,
            [.. ids.Select(id => new PersonRefDto(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person")).OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)],
            canManage,
            canAddWithoutAccess);
    }

    [LoggerMessage(EventId = 4210, Level = LogLevel.Information, Message = "Person {PersonId} now watches work item {WorkItemId}")]
    private static partial void LogAdded(ILogger logger, Guid personId, Guid workItemId);

    [LoggerMessage(EventId = 4211, Level = LogLevel.Information, Message = "Person {PersonId} no longer watches work item {WorkItemId}")]
    private static partial void LogRemoved(ILogger logger, Guid personId, Guid workItemId);

    [LoggerMessage(EventId = 4212, Level = LogLevel.Warning, Message = "Denied {Action} of a watcher on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, string action, Guid workItemId);
}
