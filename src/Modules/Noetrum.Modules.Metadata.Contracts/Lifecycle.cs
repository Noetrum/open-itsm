using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>A status of a lifecycle. Inactive statuses can't be entered, but records already in one stay valid.</summary>
public sealed record StatusInfo(string Key, string Label, StateCategory Category, bool IsActive);

/// <summary>The effective lifecycle of a type, as record-owning modules enforce it.</summary>
/// <param name="Transitions">Status key to the statuses it may move to. Statuses without an entry are final.</param>
public sealed record LifecycleInfo(string InitialStatus, IReadOnlyList<StatusInfo> Statuses, IReadOnlyDictionary<string, IReadOnlyList<string>> Transitions)
{
    public StatusInfo? Find(string key) => Statuses.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal));

    public IReadOnlyList<string> NextStatuses(string from) => Transitions.GetValueOrDefault(from, []);

    /// <summary>
    /// Whether a record in <paramref name="from"/> may move to <paramref name="to"/>. The target must be an
    /// active status. A record whose current status is no longer part of the lifecycle (its type's lifecycle
    /// was switched to another list) may move to any active status, so it can always be repaired.
    /// </summary>
    public bool CanTransition(string from, string to) =>
        Find(to) is { IsActive: true } && (Find(from) is null || NextStatuses(from).Contains(to, StringComparer.Ordinal));
}
