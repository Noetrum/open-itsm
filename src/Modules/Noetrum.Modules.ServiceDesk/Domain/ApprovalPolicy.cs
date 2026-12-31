using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Where a stage's approvers come from.</summary>
/// <remarks>Extensible: clients should tolerate kinds added later.</remarks>
public enum ApproverSource
{
    /// <summary>The team doing the work: any member of the work item's assignment group.</summary>
    AssignmentGroup = 0,

    /// <summary>Members of a named group, such as a change advisory board.</summary>
    Group = 1,

    /// <summary>One named person.</summary>
    Person = 2,

    /// <summary>
    /// The team doing the work, narrowed to the people it chose: members of the group whose key is the assignment
    /// group's key plus the stage's <see cref="ApprovalStage.ApproverGroupSuffix"/>. A separate source rather than an
    /// option on <see cref="AssignmentGroup"/>, so a version that doesn't know it refuses the stage instead of letting
    /// the whole team approve.
    /// </summary>
    TeamApprovers = 3,

    /// <summary>
    /// The manager of the person the item is for (its requested-for person, else its requester). If that manager is
    /// involved in the item, such as by raising it, the next manager up decides instead. Being named this way is
    /// enough to decide: managers needn't hold <c>workitems.approve</c>.
    /// </summary>
    RequesterManager = 4,
}

/// <summary>One step of an approval. Any one of its approvers approves it; any rejection rejects the whole request.</summary>
/// <param name="GroupKey">For <see cref="ApproverSource.Group"/>: the group's key, resolved when approval is requested.</param>
/// <param name="PersonId">For <see cref="ApproverSource.Person"/>.</param>
/// <param name="ApproverGroupSuffix">
/// For <see cref="ApproverSource.TeamApprovers"/>: approvers are the members of the team's approvers group, whose key
/// is the team's key followed by this (for example <c>-approvers</c>).
/// </param>
public sealed record ApprovalStage(
    string Key,
    string Name,
    ApproverSource Source,
    string? GroupKey = null,
    Guid? PersonId = null,
    // Left out when unset, so stages stored before it existed (and the seeded policies) serialize as they did.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ApproverGroupSuffix = null)
{
    public const int SuffixMaxLength = 30;

    /// <summary>The suffix the seeded team stages use.</summary>
    public const string DefaultApproverGroupSuffix = "-approvers";
}

/// <summary>
/// Which work items need approval before work starts, and the stages that approval goes through. A policy for changes
/// applies to those whose change type matches; changes no active policy matches need no approval (standard changes are
/// pre-approved by having none). A policy for service requests applies to requests for the catalog items that name it.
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

    /// <summary>The core type the policy covers: <c>change</c> or <c>service_request</c>.</summary>
    public string CoreTypeKey { get; private init; }

    /// <summary>The change type value (from the <c>change_type</c> list) the policy covers; null for service requests.</summary>
    public string? ChangeType { get; set; }

    public bool IsActive { get; set; } = true;

    public List<ApprovalStage> Stages { get; set; } = [];

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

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
