using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>
/// The statuses and allowed transitions of a type. Inherited by descendants until one defines its own;
/// work item types without one use <see cref="CoreLifecycles.WorkItem"/>.
/// </summary>
[Audited("metadata.lifecycle")]
public sealed class LifecycleDefinition
{
    public LifecycleDefinition(Guid id, string typeKey, string statusListKey, string initialStatus, JsonObject transitions)
    {
        Id = id;
        TypeKey = typeKey;
        StatusListKey = statusListKey;
        InitialStatus = initialStatus;
        Transitions = transitions;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary>The value list holding the statuses; every value must have a state category.</summary>
    public string StatusListKey { get; set; }

    public string InitialStatus { get; set; }

    /// <summary>Status key to the array of status keys it may move to. Statuses without an entry are final.</summary>
    public JsonObject Transitions { get; set; }

    [AuditIgnore]
    public ulong Version { get; private set; }
}

/// <summary>An effective lifecycle: its statuses resolved from the list.</summary>
/// <param name="DeclaredOn">The type that defines it, or <c>work_item</c> for the built-in default.</param>
public sealed record LifecycleSnapshot(
    string DeclaredOn,
    bool IsCore,
    ListSnapshot Statuses,
    string InitialStatus,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Transitions)
{
    public IReadOnlyList<string> NextStatuses(string from) => Transitions.GetValueOrDefault(from, []);

    public static LifecycleSnapshot From(LifecycleDefinition definition, ListSnapshot statuses) => new(
        definition.TypeKey,
        IsCore: false,
        statuses,
        definition.InitialStatus,
        definition.Transitions.ToDictionary(
            t => t.Key,
            t => (IReadOnlyList<string>)[.. (t.Value as JsonArray ?? []).Select(v => v?.GetValue<string>() ?? string.Empty)],
            StringComparer.Ordinal));
}

public static class CoreLifecycles
{
    /// <summary>The default for every work item type: new → in progress ⇄ on hold → resolved → closed.</summary>
    public static LifecycleSnapshot WorkItem { get; } = new(
        CoreTypes.WorkItem,
        IsCore: true,
        CoreValueLists.All.Single(l => l.Key == CoreValueLists.WorkItemStatus),
        CoreStatuses.New,
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [CoreStatuses.New] = [CoreStatuses.InProgress, CoreStatuses.OnHold, CoreStatuses.Resolved, CoreStatuses.Closed],
            [CoreStatuses.InProgress] = [CoreStatuses.OnHold, CoreStatuses.Resolved],
            [CoreStatuses.OnHold] = [CoreStatuses.InProgress, CoreStatuses.Resolved],
            [CoreStatuses.Resolved] = [CoreStatuses.InProgress, CoreStatuses.Closed],
            [CoreStatuses.Closed] = [],
        });
}
