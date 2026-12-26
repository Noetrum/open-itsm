using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>How the source relates to the target, read "source {kind} target" (e.g. app RunsOn server).</summary>
/// <remarks>A code vocabulary that may gain values; show kinds you don't know as they are.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<RelationshipKind>))]
public enum RelationshipKind
{
    DependsOn = 0,
    RunsOn = 1,
    HostedOn = 2,
    ConnectedTo = 3,
    Contains = 4,
    Uses = 5,
}

/// <summary>A directed relationship between two configuration items. Relationships are added and removed, never edited.</summary>
[Audited("cmdb.relationship")]
public sealed class CiRelationship(Guid id, Guid sourceId, RelationshipKind kind, Guid targetId, DateTimeOffset createdAt)
{
    public Guid Id { get; private init; } = id;

    public Guid SourceId { get; private init; } = sourceId;

    public RelationshipKind Kind { get; private init; } = kind;

    public Guid TargetId { get; private init; } = targetId;

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}

/// <summary>A configuration item a work item is about (an affected CI).</summary>
[Audited("cmdb.work_item_link")]
public sealed class WorkItemLink(Guid id, Guid workItemId, Guid itemId, Guid createdById, DateTimeOffset createdAt)
{
    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid ItemId { get; private init; } = itemId;

    public Guid CreatedById { get; private init; } = createdById;

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
