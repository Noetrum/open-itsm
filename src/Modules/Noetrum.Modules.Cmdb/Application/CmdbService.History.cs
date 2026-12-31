using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.People.Contracts;
using Noetrum.Persistence.Auditing;

namespace Noetrum.Modules.Cmdb.Application;

/// <remarks>A code vocabulary that may gain values; skip kinds you don't know.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CiHistoryEntryKind>))]
public enum CiHistoryEntryKind
{
    Created,
    Changed,
}

/// <summary>Who made a change.</summary>
/// <remarks>A code vocabulary that may gain values; show unknown kinds by their display name.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CiHistoryActorKind>))]
public enum CiHistoryActorKind
{
    Person,
    Integration,
    System,
}

/// <param name="PersonId">Set for people and integrations that are known.</param>
public sealed record CiHistoryActorDto(CiHistoryActorKind Kind, Guid? PersonId, string DisplayName);

/// <param name="Field">The field's path, such as <c>status</c>, <c>ownerGroupId</c> or <c>ext.serial_number</c>.</param>
/// <param name="OldDisplay">The group's name, for the support group; null for other fields.</param>
/// <param name="RuleKey">Set when a business rule, rather than the actor, produced the new value.</param>
public sealed record CiHistoryChangeDto(string Field, JsonNode? Old, JsonNode? New, string? OldDisplay, string? NewDisplay, string? RuleKey);

public sealed record CiHistoryEntryDto(Guid Id, CiHistoryEntryKind Kind, DateTimeOffset OccurredAt, CiHistoryActorDto Actor, IReadOnlyList<CiHistoryChangeDto> Changes);

/// <param name="NextBefore">Pass as <c>before</c> to fetch older entries; <c>null</c> on the last page.</param>
public sealed record CiHistoryPage(IReadOnlyList<CiHistoryEntryDto> Items, Guid? NextBefore);

/// <summary>
/// An item's changes from the audit log, for whoever can read the item. They see all its fields already; the log's technical
/// details (subjects, trace ids) stay with <c>audit.read</c>.
/// </summary>
public sealed partial class CmdbService
{
    private const string ItemAuditType = "cmdb.item";

    public async Task<CmdbResult<CiHistoryPage>> GetHistoryAsync(Guid id, Guid? before, int? limit, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return CmdbError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        if (!await db.Items.AnyAsync(i => i.Id == id, cancellationToken))
        {
            return CmdbError.NotFound;
        }

        var entityId = id.ToString("D", CultureInfo.InvariantCulture);
        var query = db.AuditEntries.AsNoTracking().Where(e => e.EntityType == ItemAuditType && e.EntityId == entityId);
        if (before is { } cursor)
        {
            query = query.Where(e => e.Id.CompareTo(cursor) < 0);
        }

        // Ids are time-ordered, so they double as the cursor.
        var entries = await query.OrderByDescending(e => e.Id).Take(take + 1).ToListAsync(cancellationToken);
        var hasMore = entries.Count > take;
        entries = [.. entries.Take(take)];

        var subjects = entries.Where(e => e.ActorKind is AuditActorKind.User or AuditActorKind.Service).Select(e => e.ActorId).Distinct(StringComparer.Ordinal).ToList();
        var people = await directory.GetPeopleBySubjectAsync(subjects, cancellationToken);
        var groupIds = entries.SelectMany(e => e.Changes).Where(IsGroup).SelectMany(c => new[] { AsGuid(c.Old), AsGuid(c.New) }).OfType<Guid>().Distinct().ToList();
        var groups = await directory.GetGroupsAsync(groupIds, cancellationToken);

        return new CiHistoryPage(
            [
                .. entries.Select(e => new CiHistoryEntryDto(
                    e.Id,
                    e.Action == AuditAction.Created ? CiHistoryEntryKind.Created : CiHistoryEntryKind.Changed,
                    e.OccurredAt,
                    ActorOf(e, people),
                    [
                        .. e.Changes.Where(c => c.Path != "coreTypeKey").Select(c => new CiHistoryChangeDto(
                            c.Path, c.Old?.DeepClone(), c.New?.DeepClone(), GroupName(c, c.Old, groups), GroupName(c, c.New, groups), c.RuleKey)),
                    ])),
            ],
            hasMore ? entries[^1].Id : null);
    }

    private static bool IsGroup(AuditChange change) => change.Path == "ownerGroupId";

    private static Guid? AsGuid(JsonNode? value) =>
        value is JsonValue v && v.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    private static string? GroupName(AuditChange change, JsonNode? value, IReadOnlyDictionary<Guid, GroupInfo> groups) =>
        IsGroup(change) && AsGuid(value) is { } id ? groups.GetValueOrDefault(id)?.Name ?? "Unknown group" : null;

    private static CiHistoryActorDto ActorOf(AuditEntry entry, IReadOnlyDictionary<string, PersonInfo> people)
    {
        var person = people.GetValueOrDefault(entry.ActorId);
        return entry.ActorKind switch
        {
            AuditActorKind.User => new CiHistoryActorDto(CiHistoryActorKind.Person, person?.Id, person?.DisplayName ?? "Unknown person"),
            AuditActorKind.Service => new CiHistoryActorDto(CiHistoryActorKind.Integration, person?.Id, person?.DisplayName ?? "An integration"),
            _ => new CiHistoryActorDto(CiHistoryActorKind.System, null, "System"),
        };
    }
}
