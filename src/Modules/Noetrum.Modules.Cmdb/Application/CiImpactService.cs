using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ImpactDirection>))]
public enum ImpactDirection
{
    /// <summary>What stops working, or may, when the item does.</summary>
    Affects = 0,

    /// <summary>What the item can't work without.</summary>
    Needs = 1,
}

/// <param name="Step">How many relationships away it is, by the shortest way; 0 for the items the map starts from.</param>
public sealed record ImpactItemDto(Guid Id, string TypeKey, string Name, CiStatus Status, int Step);

/// <summary>Read "source kind target".</summary>
public sealed record ImpactLinkDto(Guid SourceId, RelationshipKind Kind, Guid TargetId);

/// <param name="Items">Nearest first.</param>
/// <param name="Links">The relationships followed, all between items in <paramref name="Items"/>.</param>
/// <param name="IsTruncated">Whether there's more than the map shows.</param>
public sealed record ImpactDto(IReadOnlyList<ImpactItemDto> Items, IReadOnlyList<ImpactLinkDto> Links, bool IsTruncated);

/// <summary>
/// Follows relationships from one or more items to everything an outage or change of them affects, or to everything they need.
/// Retired items are left out, and so is <see cref="RelationshipKind.ConnectedTo"/>, which doesn't say which side needs the other.
/// </summary>
public sealed class CiImpactService(CmdbDbContext db, WorkItemLinkService links)
{
    public const int MaxItems = 200;
    public const int MaxSteps = 10;
    private const int MaxLinksPerStep = 1000;

    /// <summary>The source is affected when the target fails.</summary>
    private static readonly RelationshipKind[] SourceNeedsTarget =
        [RelationshipKind.DependsOn, RelationshipKind.RunsOn, RelationshipKind.HostedOn, RelationshipKind.Uses];

    /// <summary>The target is affected when the source fails: a rack takes its servers down, but not the other way round.</summary>
    private static readonly RelationshipKind[] TargetNeedsSource = [RelationshipKind.Contains];

    private sealed record Found(Guid SourceId, RelationshipKind Kind, Guid TargetId, Guid OtherId, string TypeKey, string Name, CiStatus Status);

    /// <summary>Null when the item doesn't exist.</summary>
    public async Task<ImpactDto?> OfItemAsync(Guid itemId, ImpactDirection direction, CancellationToken cancellationToken)
    {
        var start = await db.Items.AsNoTracking().Where(i => i.Id == itemId)
            .Select(i => new ImpactItemDto(i.Id, i.TypeKey, i.Name, i.Status, 0))
            .ToListAsync(cancellationToken);
        return start.Count == 0 ? null : await FollowAsync(start, direction, cancellationToken);
    }

    /// <summary>From all the items linked to a work item. Null when the caller can't read the work item.</summary>
    public async Task<ImpactDto?> OfWorkItemAsync(Guid workItemId, ImpactDirection direction, CancellationToken cancellationToken)
    {
        if (await links.ListForWorkItemAsync(workItemId, cancellationToken) is not { } linked)
        {
            return null;
        }

        var map = await FollowAsync([.. linked.Take(MaxItems).Select(i => new ImpactItemDto(i.Id, i.TypeKey, i.Name, i.Status, 0))], direction, cancellationToken);
        return linked.Count > MaxItems ? map with { IsTruncated = true } : map;
    }

    private async Task<ImpactDto> FollowAsync(List<ImpactItemDto> start, ImpactDirection direction, CancellationToken cancellationToken)
    {
        var items = new List<ImpactItemDto>(start);
        var known = start.Select(i => i.Id).ToHashSet();
        var followed = new List<ImpactLinkDto>();
        var isTruncated = false;
        var from = start.Where(i => i.Status != CiStatus.Retired).Select(i => i.Id).ToList();

        // One step past the last finds the links among the items shown, and whether there are more.
        for (var step = 1; from.Count > 0; step++)
        {
            var (incoming, outgoing) = direction == ImpactDirection.Affects ? (SourceNeedsTarget, TargetNeedsSource) : (TargetNeedsSource, SourceNeedsTarget);
            List<Found> found = [.. await ToTargetsAsync(from, incoming, cancellationToken), .. await FromSourcesAsync(from, outgoing, cancellationToken)];
            isTruncated |= found.Count > MaxLinksPerStep;

            var next = new List<Guid>();
            foreach (var link in found.Take(MaxLinksPerStep))
            {
                if (!known.Contains(link.OtherId))
                {
                    if (step > MaxSteps || items.Count >= MaxItems)
                    {
                        isTruncated = true;
                        continue;
                    }

                    known.Add(link.OtherId);
                    items.Add(new ImpactItemDto(link.OtherId, link.TypeKey, link.Name, link.Status, step));
                    next.Add(link.OtherId);
                }

                followed.Add(new ImpactLinkDto(link.SourceId, link.Kind, link.TargetId));
            }

            from = next;
        }

        return new ImpactDto(items, followed, isTruncated);
    }

    private Task<List<Found>> ToTargetsAsync(List<Guid> targets, RelationshipKind[] kinds, CancellationToken cancellationToken) =>
        db.Relationships.AsNoTracking().Where(r => targets.Contains(r.TargetId) && kinds.Contains(r.Kind))
            .Join(db.Items.Where(i => i.Status != CiStatus.Retired), r => r.SourceId, i => i.Id, (r, i) => new { r, i })
            .OrderBy(x => x.r.Id)
            .Take(MaxLinksPerStep + 1)
            .Select(x => new Found(x.r.SourceId, x.r.Kind, x.r.TargetId, x.i.Id, x.i.TypeKey, x.i.Name, x.i.Status))
            .ToListAsync(cancellationToken);

    private Task<List<Found>> FromSourcesAsync(List<Guid> sources, RelationshipKind[] kinds, CancellationToken cancellationToken) =>
        db.Relationships.AsNoTracking().Where(r => sources.Contains(r.SourceId) && kinds.Contains(r.Kind))
            .Join(db.Items.Where(i => i.Status != CiStatus.Retired), r => r.TargetId, i => i.Id, (r, i) => new { r, i })
            .OrderBy(x => x.r.Id)
            .Take(MaxLinksPerStep + 1)
            .Select(x => new Found(x.r.SourceId, x.r.Kind, x.r.TargetId, x.i.Id, x.i.TypeKey, x.i.Name, x.i.Status))
            .ToListAsync(cancellationToken);
}
