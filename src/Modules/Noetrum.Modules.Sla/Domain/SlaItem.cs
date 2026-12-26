using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Sla.Domain;

/// <summary>
/// A work item the SLA module has seen created, and the policy chosen for it then (none when no policy matched).
/// The policy's key and name are copied, so timers outlive changes to the policy.
/// </summary>
public sealed class SlaItem
{
    public SlaItem(Guid workItemId, string typeKey, DateTimeOffset startedAt, StateCategory initialCategory, Guid? policyId, string? policyKey, string? policyName)
    {
        WorkItemId = workItemId;
        TypeKey = typeKey;
        StartedAt = startedAt;
        InitialCategory = initialCategory;
        PolicyId = policyId;
        PolicyKey = policyKey;
        PolicyName = policyName;
    }

    public Guid WorkItemId { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary>When the item was created; both timers start here.</summary>
    public DateTimeOffset StartedAt { get; private init; }

    public StateCategory InitialCategory { get; private init; }

    public Guid? PolicyId { get; private init; }

    public string? PolicyKey { get; private init; }

    public string? PolicyName { get; private init; }

    public bool HasSla => PolicyId is not null;
}
