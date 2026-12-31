using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Sla.Domain;

/// <summary>
/// Which work items get which targets. When an item is created, the first enabled policy (by order, then key) whose
/// type is the item's type or an ancestor of it, and whose condition holds, starts its timers.
/// </summary>
[Audited("sla.policy")]
public sealed class SlaPolicy
{
    public SlaPolicy(Guid id, string key, string name, string typeKey, Guid calendarId)
    {
        Id = id;
        Key = key;
        Name = name;
        TypeKey = typeKey;
        CalendarId = calendarId;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; set; }

    public string? Description { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>The policy applies to items of this type and of every type derived from it.</summary>
    public string TypeKey { get; set; }

    /// <summary>JSON Logic over the item. <c>null</c> means always. A condition that fails to evaluate doesn't match.</summary>
    public JsonObject? Condition { get; set; }

    /// <summary>Policies are tried in ascending order, then by key.</summary>
    public int Order { get; set; }

    /// <summary>Business minutes to the first response; null for no response target.</summary>
    public int? ResponseMinutes { get; set; }

    /// <summary>Business minutes to resolution; null for no resolution target.</summary>
    public int? ResolutionMinutes { get; set; }

    public Guid CalendarId { get; set; }

    [AuditIgnore]
    public ulong Version { get; private set; }
}
