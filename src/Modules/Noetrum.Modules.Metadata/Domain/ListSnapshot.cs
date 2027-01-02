using System.Collections.Frozen;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>One value of a list, as validation and forms see it.</summary>
/// <param name="ParentKey">For dependent lists (subcategories): the key of the value it belongs under.</param>
/// <param name="Translations">Language to the label in it; <c>null</c> without translations.</param>
public sealed record ListValue(string Key, string Label, int SortOrder, bool IsActive, StateCategory? StateCategory = null, string? ParentKey = null, IReadOnlyDictionary<string, string>? Translations = null);

/// <summary>An immutable list of values, built-in or admin-defined, ordered by sort order then key.</summary>
public sealed class ListSnapshot
{
    private readonly FrozenDictionary<string, ListValue> _byKey;

    public ListSnapshot(string key, string name, string? description, bool isCore, IEnumerable<ListValue> values)
    {
        Key = key;
        Name = name;
        Description = description;
        IsCore = isCore;
        Values = [.. values.OrderBy(v => v.SortOrder).ThenBy(v => v.Key, StringComparer.Ordinal)];
        _byKey = Values.ToFrozenDictionary(v => v.Key, StringComparer.Ordinal);
    }

    public string Key { get; }

    public string Name { get; }

    public string? Description { get; }

    public bool IsCore { get; }

    public IReadOnlyList<ListValue> Values { get; }

    public bool TryGet(string key, out ListValue value) => _byKey.TryGetValue(key, out value!);

    public static ListSnapshot From(ValueList list) =>
        new(list.Key, list.Name, list.Description, isCore: false,
            list.Items.Select(i => new ListValue(i.Key, i.Label, i.SortOrder, i.IsActive, i.StateCategory, i.ParentKey,
                i.Translations?.ToDictionary(t => t.Key, t => t.Value!.GetValue<string>(), StringComparer.Ordinal))));
}

/// <summary>Lists shipped in code. They can't be edited; to change one, create a list and point fields or lifecycles at it.</summary>
public static class CoreValueLists
{
    public const string WorkItemStatus = "work_item_status";

    public static IReadOnlyList<ListSnapshot> All { get; } =
    [
        new(WorkItemStatus, "Work item status", "Statuses of the default work item lifecycle.", isCore: true,
        [
            new(CoreStatuses.New, "New", 10, true, StateCategory.New),
            new(CoreStatuses.InProgress, "In progress", 20, true, StateCategory.Active),
            new(CoreStatuses.OnHold, "On hold", 30, true, StateCategory.Pending),
            new(CoreStatuses.Resolved, "Resolved", 40, true, StateCategory.Resolved),
            new(CoreStatuses.Closed, "Closed", 50, true, StateCategory.Closed),
        ]),
    ];
}

public static class CoreStatuses
{
    public const string New = "new";
    public const string InProgress = "in_progress";
    public const string OnHold = "on_hold";
    public const string Resolved = "resolved";
    public const string Closed = "closed";
}
