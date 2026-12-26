using System.Text.Json.Nodes;

namespace Noetrum.Persistence.Auditing;

public enum AuditAction
{
    Created = 0,
    Updated = 1,
    Deleted = 2,
}

public enum AuditActorKind
{
    User = 0,
    Service = 1,
    System = 2,
    Rule = 3,

    /// <summary>An automation rule acting after a save; the actor id is <c>automation:&lt;rule key&gt;</c>.</summary>
    Automation = 4,
}

/// <summary>One field-level change. JSON properties are expanded to key paths such as <c>ext.severity</c>.</summary>
/// <param name="RuleKey">The business rule that set the final value, when a rule (not the actor) made the change.</param>
public sealed record AuditChange(string Path, JsonNode? Old, JsonNode? New, string? RuleKey = null);

/// <summary>Append-only record of a change to an audited entity, written in the same transaction as the change.</summary>
public sealed class AuditEntry
{
    public AuditEntry(
        Guid id,
        DateTimeOffset occurredAt,
        string actorId,
        AuditActorKind actorKind,
        AuditAction action,
        string entityType,
        string entityId,
        IReadOnlyList<AuditChange> changes,
        string? traceId,
        string? via = null,
        string? viaReference = null)
    {
        Via = via;
        ViaReference = viaReference;
        Id = id;
        OccurredAt = occurredAt;
        ActorId = actorId;
        ActorKind = actorKind;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Changes = changes;
        TraceId = traceId;
    }

    public Guid Id { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    /// <summary>OIDC subject, service principal id, rule key, or <c>system</c>.</summary>
    public string ActorId { get; private init; }

    public AuditActorKind ActorKind { get; private init; }

    public AuditAction Action { get; private init; }

    public string EntityType { get; private init; }

    public string EntityId { get; private init; }

    public IReadOnlyList<AuditChange> Changes { get; private init; }

    public string? TraceId { get; private init; }

    /// <summary>The channel the change came through when it wasn't the API (see <see cref="AuditActor.Via"/>).</summary>
    public string? Via { get; private init; }

    public string? ViaReference { get; private init; }
}
