using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed partial class WorkItemService
{
    public const int MaxGroups = 100;

    /// <summary>Filter fields the list can be grouped by.</summary>
    public static readonly IReadOnlyList<string> GroupFields = ["assigneeId", "assignmentGroupId", "priority", "stateCategory", "status", "typeKey"];

    internal sealed record GroupRow(string? Value, string Label, int Count, StateCategory? StateCategory, string Order);

    /// <summary>
    /// How many of the items the list would return fall under each value of a field. Counts cover only what the caller
    /// can read, like the list itself.
    /// </summary>
    public async Task<WorkItemResult<WorkItemGroups>> GroupAsync(string? by, WorkItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (by is null || !GroupFields.Contains(by, StringComparer.Ordinal))
        {
            return WorkItemError.Invalid("by", $"Group by {string.Join(", ", GroupFields)}.");
        }

        var actor = await GetActorAsync(cancellationToken);
        var (items, invalid) = await QueryAsync(actor, query, cancellationToken);
        if (items is null)
        {
            return invalid!;
        }

        var rows = await CountGroupsAsync(items, by, cancellationToken);

        // The biggest groups are kept when there are too many to show, then all are put in reading order.
        var shown = InReadingOrder(rows.OrderByDescending(r => r.Count).ThenBy(r => r.Value, StringComparer.Ordinal).Take(MaxGroups))
            .Select(r => new WorkItemGroupDto(r.Value, r.Label, r.Count, r.StateCategory, FilterFor(by, r.Value)))
            .ToList();
        LogGrouped(logger, by, rows.Count);
        return new WorkItemGroups(by, rows.Sum(r => r.Count), rows.Count, shown);
    }

    internal static IEnumerable<GroupRow> InReadingOrder(IEnumerable<GroupRow> rows) =>
        rows.OrderBy(r => r.Value is not null)
            .ThenBy(r => r.Order, StringComparer.Ordinal)
            .ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Value, StringComparer.Ordinal);

    /// <summary>How many of the items have each value of one of <see cref="GroupFields"/>, in no order.</summary>
    internal async Task<List<GroupRow>> CountGroupsAsync(IQueryable<WorkItem> items, string by, CancellationToken cancellationToken) =>
        by switch
        {
            "assigneeId" => await GroupByAssigneeAsync(items, cancellationToken),
            "assignmentGroupId" => await GroupByTeamAsync(items, cancellationToken),
            "priority" => [.. (await items.GroupBy(w => w.Priority).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken))
                .Select(g => new GroupRow(g.Key.ToString(CultureInfo.InvariantCulture), $"P{g.Key}", g.Count, null, g.Key.ToString("D10", CultureInfo.InvariantCulture)))],
            "stateCategory" => [.. (await items.GroupBy(w => w.StateCategory).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken))
                .Select(g => new GroupRow(g.Key.ToString(), g.Key.ToString(), g.Count, g.Key, Position(g.Key)))],
            "status" => await GroupByStatusAsync(items, cancellationToken),
            _ => await GroupByTypeAsync(items, cancellationToken),
        };

    private static string Position(StateCategory category) => ((int)category).ToString("D2", CultureInfo.InvariantCulture);

    internal static string FilterFor(string by, string? value)
    {
        JsonNode? operand = by == "priority" ? int.Parse(value!, CultureInfo.InvariantCulture) : value;
        return new JsonObject { ["=="] = new JsonArray(new JsonObject { ["var"] = by }, operand) }.ToJsonString();
    }

    private async Task<List<GroupRow>> GroupByAssigneeAsync(IQueryable<WorkItem> items, CancellationToken cancellationToken)
    {
        var counts = await items.GroupBy(w => w.AssigneeId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync(counts.Where(c => c.Key is not null).Select(c => c.Key!.Value).ToHashSet(), cancellationToken);
        return [.. counts.Select(c => c.Key is not { } id
            ? new GroupRow(null, "Unassigned", c.Count, null, "")
            : new GroupRow(id.ToString(), people.TryGetValue(id, out var person) ? person.DisplayName : "Unknown person", c.Count, null, ""))];
    }

    private async Task<List<GroupRow>> GroupByTeamAsync(IQueryable<WorkItem> items, CancellationToken cancellationToken)
    {
        var counts = await items.GroupBy(w => w.AssignmentGroupId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var teams = await directory.GetGroupsAsync(counts.Where(c => c.Key is not null).Select(c => c.Key!.Value).ToHashSet(), cancellationToken);
        return [.. counts.Select(c => c.Key is not { } id
            ? new GroupRow(null, "No group", c.Count, null, "")
            : new GroupRow(id.ToString(), teams.TryGetValue(id, out var team) ? team.Name : "Unknown group", c.Count, null, ""))];
    }

    private async Task<List<GroupRow>> GroupByTypeAsync(IQueryable<WorkItem> items, CancellationToken cancellationToken)
    {
        var counts = await items.GroupBy(w => w.TypeKey).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var rows = new List<GroupRow>();
        foreach (var count in counts)
        {
            var type = await schemas.GetTypeAsync(count.Key, cancellationToken);
            rows.Add(new GroupRow(count.Key, type?.Name ?? count.Key, count.Count, null, ""));
        }

        return rows;
    }

    /// <summary>Types may label one status differently, or give it another state; the group takes them from the type with the most items.</summary>
    private async Task<List<GroupRow>> GroupByStatusAsync(IQueryable<WorkItem> items, CancellationToken cancellationToken)
    {
        var counts = await items.GroupBy(w => new { w.Status, w.TypeKey, w.StateCategory })
            .Select(g => new { g.Key.Status, g.Key.TypeKey, g.Key.StateCategory, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var rows = new List<GroupRow>();
        foreach (var status in counts.GroupBy(c => c.Status, StringComparer.Ordinal))
        {
            var main = status.OrderByDescending(c => c.Count).ThenBy(c => c.TypeKey, StringComparer.Ordinal).First();
            var lifecycle = await schemas.GetLifecycleAsync(main.TypeKey, cancellationToken);
            rows.Add(new GroupRow(status.Key, lifecycle?.Find(status.Key)?.Label ?? status.Key, status.Sum(c => c.Count), main.StateCategory, Position(main.StateCategory)));
        }

        return rows;
    }

    [LoggerMessage(EventId = 4331, Level = LogLevel.Debug, Message = "Grouped work items by {Field}: {Count} groups")]
    private static partial void LogGrouped(ILogger logger, string field, int count);
}
