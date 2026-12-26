using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Noetrum.Persistence.Auditing;

namespace Noetrum.Modules.Audit;

public sealed record AuditEntryDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    string ActorId,
    AuditActorKind ActorKind,
    AuditAction Action,
    string EntityType,
    string EntityId,
    IReadOnlyList<AuditChangeDto> Changes,
    string? TraceId,
    string? Via,
    string? ViaReference);

/// <param name="RuleKey">Set when a business rule, rather than the actor, produced the new value.</param>
public sealed record AuditChangeDto(string Path, JsonNode? Old, JsonNode? New, string? RuleKey);

public sealed record AuditPage(IReadOnlyList<AuditEntryDto> Items, Guid? NextBefore);

internal static class AuditEndpoints
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>Newest first. Pass <c>nextBefore</c> from the previous page as <c>before</c> to continue.</summary>
    /// <param name="from">Entries at or after this time.</param>
    /// <param name="to">Entries before this time.</param>
    public static async Task<Results<Ok<AuditPage>, ValidationProblem>> Query(
        AuditDbContext db,
        string? entityType,
        string? entityId,
        string? actorId,
        Guid? before,
        int? limit,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultLimit;
        if (take is < 1 or > MaxLimit)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = [$"limit must be between 1 and {MaxLimit}."] });
        }

        if (entityId is not null && entityType is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["entityType"] = ["entityType is required when filtering by entityId."] });
        }

        if (from is { } start && to is { } end && start >= end)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["to must be later than from."] });
        }

        var query = db.AuditEntries.AsNoTracking();

        // Npgsql only writes UTC values to timestamptz parameters.
        if (from is { } since)
        {
            var utc = since.ToUniversalTime();
            query = query.Where(e => e.OccurredAt >= utc);
        }

        if (to is { } until)
        {
            var utc = until.ToUniversalTime();
            query = query.Where(e => e.OccurredAt < utc);
        }
        if (entityType is not null)
        {
            query = query.Where(e => e.EntityType == entityType);
        }

        if (entityId is not null)
        {
            query = query.Where(e => e.EntityId == entityId);
        }

        if (actorId is not null)
        {
            query = query.Where(e => e.ActorId == actorId);
        }

        // Ids are UUIDv7 (time-ordered), so they double as a stable keyset cursor.
        if (before is { } cursor)
        {
            query = query.Where(e => e.Id.CompareTo(cursor) < 0);
        }

        var entries = await query
            .OrderByDescending(e => e.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);

        var items = entries.Take(take)
            .Select(e => new AuditEntryDto(
                e.Id,
                e.OccurredAt,
                e.ActorId,
                e.ActorKind,
                e.Action,
                e.EntityType,
                e.EntityId,
                [.. e.Changes.Select(c => new AuditChangeDto(c.Path, c.Old, c.New, c.RuleKey))],
                e.TraceId,
                e.Via,
                e.ViaReference))
            .ToList();

        return TypedResults.Ok(new AuditPage(items, entries.Count > take ? items[^1].Id : null));
    }
}
