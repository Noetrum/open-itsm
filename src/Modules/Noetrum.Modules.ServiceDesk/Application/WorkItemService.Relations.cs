using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Links between work items (incident caused by a problem, problem fixed by a change). Listing needs read access to
/// the item and shows only related items the caller can read too; adding or removing needs <c>workitems.update</c> on
/// the item and read access to the other one. Items out of reach are reported as not found.
/// </summary>
public sealed partial class WorkItemService
{
    /// <summary>Most relations one item can have, counting both directions, so a page of them stays bounded.</summary>
    public const int MaxRelationsPerItem = 200;

    public async Task<WorkItemResult<IReadOnlyList<WorkItemRelationDto>>> ListRelationsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await CanReadAsync(id, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        var relations = await db.Relations.AsNoTracking()
            .Where(r => r.SourceId == id || r.TargetId == id)
            .OrderByDescending(r => r.Id)
            .Take(MaxRelationsPerItem)
            .ToListAsync(cancellationToken);
        return new WorkItemResult<IReadOnlyList<WorkItemRelationDto>>(await ToRelationDtosAsync(id, relations, cancellationToken), null);
    }

    public async Task<WorkItemResult<WorkItemRelationDto>> AddRelationAsync(Guid id, AddRelationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        var source = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsUpdate))
            .Where(w => w.Id == id)
            .Select(w => new { w.Id, w.CoreTypeKey })
            .SingleOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return WorkItemError.NotFound;
        }

        if (request.Kind is not { } kind || !Enum.IsDefined(kind))
        {
            return WorkItemError.Invalid("kind", "Kind must be CausedBy, FixedBy, DuplicateOf or RelatedTo.");
        }

        if (request.TargetId is not { } targetId)
        {
            return WorkItemError.Invalid("targetId", "Choose the work item to relate to.");
        }

        if (targetId == id)
        {
            return WorkItemError.Invalid("targetId", "A work item can't be related to itself.");
        }

        var target = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(w => w.Id == targetId)
            .Select(w => new { w.Id, w.CoreTypeKey })
            .SingleOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return WorkItemError.Invalid("targetId", "Work item not found.");
        }

        if (WorkItemRelation.Refusal(kind, source.CoreTypeKey, target.CoreTypeKey) is { } refusal)
        {
            return WorkItemError.Invalid("kind", refusal);
        }

        // RelatedTo reads the same both ways, so an existing reverse link already says it.
        var existing = await db.Relations.AsNoTracking().FirstOrDefaultAsync(
            r => r.Kind == kind && ((r.SourceId == id && r.TargetId == targetId) || (kind == WorkItemRelationKind.RelatedTo && r.SourceId == targetId && r.TargetId == id)),
            cancellationToken);
        if (existing is not null)
        {
            return (await ToRelationDtosAsync(id, [existing], cancellationToken))[0];
        }

        foreach (var itemId in new[] { id, targetId })
        {
            if (await db.Relations.CountAsync(r => r.SourceId == itemId || r.TargetId == itemId, cancellationToken) >= MaxRelationsPerItem)
            {
                return WorkItemError.Conflict($"A work item can have at most {MaxRelationsPerItem} related items. Remove some first.");
            }
        }

        if (actor.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        var now = timeProvider.GetUtcNow();
        var relation = new WorkItemRelation(OrderedIds.Next(now), id, kind, targetId, me, now);
        db.Relations.Add(relation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Added concurrently: the outcome is the same.
            db.ChangeTracker.Clear();
            relation = await db.Relations.AsNoTracking().SingleAsync(r => r.SourceId == id && r.Kind == kind && r.TargetId == targetId, cancellationToken);
        }

        LogRelated(logger, id, kind, targetId);
        return (await ToRelationDtosAsync(id, [relation], cancellationToken))[0];
    }

    /// <summary>Removes a relation of the item, from either end. Not found when the caller can't edit the item or the relation isn't the item's.</summary>
    public async Task<WorkItemError?> RemoveRelationAsync(Guid id, Guid relationId, CancellationToken cancellationToken)
    {
        if (!await CanUpdateAsync(id, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        var relation = await db.Relations.SingleOrDefaultAsync(r => r.Id == relationId && (r.SourceId == id || r.TargetId == id), cancellationToken);
        if (relation is null)
        {
            return WorkItemError.Missing("Relation not found.");
        }

        db.Relations.Remove(relation);
        await db.SaveChangesAsync(cancellationToken);
        LogUnrelated(logger, relation.SourceId, relation.Kind, relation.TargetId);
        return null;
    }

    /// <summary>The relations as seen from <paramref name="id"/>, leaving out those whose other item the caller can't read.</summary>
    private async Task<IReadOnlyList<WorkItemRelationDto>> ToRelationDtosAsync(Guid id, IReadOnlyList<WorkItemRelation> relations, CancellationToken cancellationToken)
    {
        var otherIds = relations.Select(r => r.SourceId == id ? r.TargetId : r.SourceId).Distinct().ToList();
        var actor = await GetActorAsync(cancellationToken);
        var others = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(w => otherIds.Contains(w.Id))
            .ToListAsync(cancellationToken);
        var dtos = (await ToDtosAsync(others, cancellationToken)).ToDictionary(d => d.Id);

        return [.. relations
            .Select(r => (Relation: r, Outgoing: r.SourceId == id, OtherId: r.SourceId == id ? r.TargetId : r.SourceId))
            .Where(r => dtos.ContainsKey(r.OtherId))
            .Select(r =>
            {
                var other = dtos[r.OtherId];
                return new WorkItemRelationDto(
                    r.Relation.Id,
                    r.Relation.Kind,
                    r.Outgoing ? RelationDirection.Outgoing : RelationDirection.Incoming,
                    new RelatedWorkItemDto(
                        other.Id, other.Number, other.TypeKey, other.CoreTypeKey, other.Title, other.Status, other.StatusLabel, other.StateCategory, other.Priority,
                        other.Itil.Workaround, other.Itil.KnownError),
                    r.Relation.CreatedAt);
            })];
    }

    [LoggerMessage(EventId = 4060, Level = LogLevel.Information, Message = "Related work item {WorkItemId} {Kind} {TargetId}")]
    private static partial void LogRelated(ILogger logger, Guid workItemId, WorkItemRelationKind kind, Guid targetId);

    [LoggerMessage(EventId = 4061, Level = LogLevel.Information, Message = "Removed relation: work item {WorkItemId} {Kind} {TargetId}")]
    private static partial void LogUnrelated(ILogger logger, Guid workItemId, WorkItemRelationKind kind, Guid targetId);
}
