using System.Collections.Frozen;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// The default lifecycle shared by every work item type until per-type lifecycles arrive with the
/// rules engine. Each status maps to a fixed <see cref="StateCategory"/> so SLA and reporting logic
/// stays correct whatever the status is called.
/// </summary>
public static class WorkItemLifecycle
{
    public const string New = "new";
    public const string InProgress = "in_progress";
    public const string OnHold = "on_hold";
    public const string Resolved = "resolved";
    public const string Closed = "closed";

    public const string Initial = New;

    private static readonly FrozenDictionary<string, StateCategory> Categories = new Dictionary<string, StateCategory>(StringComparer.Ordinal)
    {
        [New] = StateCategory.New,
        [InProgress] = StateCategory.Active,
        [OnHold] = StateCategory.Pending,
        [Resolved] = StateCategory.Resolved,
        [Closed] = StateCategory.Closed,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, FrozenSet<string>> Transitions = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
    {
        [New] = FrozenSet.Create(StringComparer.Ordinal, InProgress, OnHold, Resolved, Closed),
        [InProgress] = FrozenSet.Create(StringComparer.Ordinal, OnHold, Resolved),
        [OnHold] = FrozenSet.Create(StringComparer.Ordinal, InProgress, Resolved),
        [Resolved] = FrozenSet.Create(StringComparer.Ordinal, InProgress, Closed),
        [Closed] = FrozenSet<string>.Empty,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IEnumerable<string> Statuses => Categories.Keys;

    public static bool TryGetCategory(string status, out StateCategory category) => Categories.TryGetValue(status, out category);

    public static bool CanTransition(string from, string to) =>
        Transitions.TryGetValue(from, out var targets) && targets.Contains(to);

    public static IReadOnlyCollection<string> NextStatuses(string from) =>
        Transitions.TryGetValue(from, out var targets) ? targets : [];
}
