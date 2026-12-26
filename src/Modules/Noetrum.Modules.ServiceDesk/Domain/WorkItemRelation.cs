using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>How one work item relates to another, read from the source item.</summary>
/// <remarks>A code vocabulary that may gain values; show unknown kinds by name.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<WorkItemRelationKind>))]
public enum WorkItemRelationKind
{
    /// <summary>An incident caused by a problem (source incident, target problem).</summary>
    CausedBy,

    /// <summary>An incident or problem fixed by a change (target change).</summary>
    FixedBy,

    /// <summary>The same issue reported twice (both of the same core type).</summary>
    DuplicateOf,

    /// <summary>Any other connection; it reads the same from both items.</summary>
    RelatedTo,
}

/// <summary>A directed link between two work items, such as incident → problem.</summary>
[Audited("servicedesk.work_item_relation")]
public sealed class WorkItemRelation(Guid id, Guid sourceId, WorkItemRelationKind kind, Guid targetId, Guid createdById, DateTimeOffset createdAt)
{
    public Guid Id { get; private init; } = id;

    public Guid SourceId { get; private init; } = sourceId;

    public WorkItemRelationKind Kind { get; private init; } = kind;

    public Guid TargetId { get; private init; } = targetId;

    public Guid CreatedById { get; private init; } = createdById;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    /// <summary>Why <paramref name="kind"/> can't join items of these core types, or null when it can.</summary>
    public static string? Refusal(WorkItemRelationKind kind, string sourceCoreType, string targetCoreType) => kind switch
    {
        WorkItemRelationKind.CausedBy when sourceCoreType != "incident" || targetCoreType != "problem" => "Only an incident can be caused by a problem.",
        WorkItemRelationKind.FixedBy when sourceCoreType is not ("incident" or "problem") || targetCoreType != "change" =>
            "Only an incident or a problem can be fixed by a change.",
        WorkItemRelationKind.DuplicateOf when sourceCoreType != targetCoreType => "A duplicate must be of the same kind of work item.",
        _ => null,
    };
}
