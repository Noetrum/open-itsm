using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Where a stage's approvers come from.</summary>
/// <remarks>Extensible: clients should tolerate kinds added later.</remarks>
public enum ApproverSource
{
    /// <summary>Members of the work item's assignment group: the team doing the work.</summary>
    AssignmentGroup = 0,

    /// <summary>Members of a named group, such as a change advisory board.</summary>
    Group = 1,

    /// <summary>One named person.</summary>
    Person = 2,
}

/// <summary>One step of an approval. Any one of its approvers approves it; any rejection rejects the whole request.</summary>
/// <param name="GroupKey">For <see cref="ApproverSource.Group"/>: the group's key, resolved when approval is requested.</param>
/// <param name="PersonId">For <see cref="ApproverSource.Person"/>.</param>
public sealed record ApprovalStage(string Key, string Name, ApproverSource Source, string? GroupKey = null, Guid? PersonId = null);

/// <summary>
/// Which work items need approval before work starts, and the stages that approval goes through. A policy applies
/// to items of its core type whose change type (for changes) matches. Items no active policy matches need no
/// approval: standard changes are pre-approved by having none.
/// </summary>
[Audited("servicedesk.approval_policy")]
public sealed class ApprovalPolicy
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 1000;
    public const int MaxStages = 5;

    public ApprovalPolicy(Guid id, string key, string name, string coreTypeKey, string? changeType, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        Name = name;
        CoreTypeKey = coreTypeKey;
        ChangeType = changeType;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>The core type the policy covers; only <c>change</c> for now.</summary>
    public string CoreTypeKey { get; private init; }

    /// <summary>The change type value (from the <c>change_type</c> list) the policy covers.</summary>
    public string? ChangeType { get; set; }

    public bool IsActive { get; set; } = true;

    public List<ApprovalStage> Stages { get; set; } = [];

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public uint Version { get; private set; }

    /// <summary>
    /// Goes up with every edit. Approvals remember the revision they were given under, so a change approved under
    /// an older version of the policy needs approving again.
    /// </summary>
    public int Revision { get; private set; } = 1;

    public void Touch(DateTimeOffset at)
    {
        UpdatedAt = at;
        Revision++;
    }
}
