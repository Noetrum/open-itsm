using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="ChangeType">For changes, the change type value the policy covers, e.g. <c>normal</c>. Null for service requests: catalog items name their policy.</param>
/// <param name="Stages">In order. Any one approver approves a stage; any rejection rejects the request.</param>
public sealed record ApprovalPolicyDto(
    string Key,
    string Name,
    string? Description,
    string CoreTypeKey,
    string? ChangeType,
    bool IsActive,
    IReadOnlyList<ApprovalStage> Stages,
    DateTimeOffset UpdatedAt);

public sealed record VersionedApprovalPolicy(ApprovalPolicyDto Policy, ulong Version);

/// <param name="CoreTypeKey"><c>change</c> (the default) or <c>service_request</c>.</param>
/// <param name="ChangeType">Required for changes; leave out for service requests.</param>
public sealed record CreateApprovalPolicyRequest(
    string Key,
    string Name,
    string? Description = null,
    string? CoreTypeKey = null,
    string? ChangeType = null,
    bool IsActive = true,
    IReadOnlyList<ApprovalStage>? Stages = null);

public sealed record UpdateApprovalPolicyRequest(
    string Name,
    string? Description = null,
    string? ChangeType = null,
    bool IsActive = true,
    IReadOnlyList<ApprovalStage>? Stages = null);

/// <summary>Asks for approval under the policy that matches the item now.</summary>
/// <param name="Comment">Shown to the approvers, e.g. why the change is needed now.</param>
public sealed record RequestApprovalRequest(string? Comment = null);

/// <param name="Comment">Required when rejecting, so the requester knows what to change.</param>
public sealed record DecideApprovalRequest(ApprovalVerdict? Verdict, string? Comment = null);

public sealed record ApprovalPersonDto(Guid Id, string DisplayName);

public sealed record ApprovalDecisionDto(ApprovalPersonDto Person, ApprovalVerdict Verdict, string? Comment, DateTimeOffset DecidedAt);

/// <param name="Status">Waiting (not reached yet), Pending (awaiting a decision), Approved or Rejected.</param>
public sealed record ApprovalStageDto(
    string Key,
    string Name,
    ApproverSource Source,
    string Status,
    IReadOnlyList<ApprovalPersonDto> Approvers,
    IReadOnlyList<ApprovalDecisionDto> Decisions);

/// <param name="CanDecide">Whether the caller may approve or reject the current stage now.</param>
public sealed record ApprovalDto(
    Guid Id,
    Guid WorkItemId,
    string PolicyKey,
    string PolicyName,
    ApprovalStatus Status,
    int CurrentStage,
    IReadOnlyList<ApprovalStageDto> Stages,
    ApprovalPersonDto RequestedBy,
    string? RequestComment,
    DateTimeOffset RequestedAt,
    DateTimeOffset? CompletedAt,
    bool CanDecide);

public sealed record VersionedApproval(ApprovalDto Approval, ulong Version);

/// <summary>What an approver needs to decide, even without other access to the item.</summary>
public sealed record ApprovalSubjectDto(
    Guid Id,
    string Number,
    string TypeKey,
    string Title,
    string? Description,
    string Status,
    string? ChangeType,
    int? Risk,
    int? Impact,
    DateTimeOffset? PlannedStartAt,
    DateTimeOffset? PlannedEndAt,
    string? ImplementationPlan,
    string? BackoutPlan,
    string? TestPlan,
    string CoreTypeKey,
    ApprovalPersonDto Requester,
    ApprovalPersonDto? RequestedFor,
    string? BusinessJustification,
    CatalogRequestDto? CatalogRequest);

public sealed record PendingApprovalDto(ApprovalDto Approval, ApprovalSubjectDto Item);
