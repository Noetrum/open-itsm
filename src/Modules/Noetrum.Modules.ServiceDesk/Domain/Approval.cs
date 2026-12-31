using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <remarks>Extensible: clients should tolerate states added later.</remarks>
public enum ApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3,

    /// <summary>The change was edited materially (plans, window, risk, type, team) after approval was requested.</summary>
    Superseded = 4,

    /// <summary>A stage waited longer than <c>Approvals:ExpireAfter</c> without a decision. Request approval again.</summary>
    Expired = 5,
}

public enum ApprovalVerdict
{
    Approved = 0,
    Rejected = 1,
}

/// <summary>
/// A request for a work item's approval under a policy. The policy's stages are copied in when it's requested, and
/// every stage's approvers are fixed then too, so later edits to the policy or group memberships don't change an
/// approval already under way. Stages run in order; the request is approved when the last one is.
/// </summary>
[Audited("servicedesk.approval")]
public sealed class Approval
{
    public const int CommentMaxLength = 2000;

    /// <summary>Most approvers one stage can have, so a large group doesn't make an unbounded request.</summary>
    public const int MaxApproversPerStage = 100;

    public Approval(Guid id, Guid workItemId, ApprovalPolicy policy, Guid requestedById, string? comment, DateTimeOffset requestedAt)
        : this(id, workItemId, policy.Id, policy.Revision, policy.Key, policy.Name, [.. policy.Stages], requestedById, requestedAt)
    {
        RequestComment = comment;
    }

    private Approval(Guid id, Guid workItemId, Guid policyId, int policyRevision, string policyKey, string policyName, List<ApprovalStage> stages, Guid requestedById, DateTimeOffset requestedAt)
    {
        Id = id;
        WorkItemId = workItemId;
        PolicyId = policyId;
        PolicyRevision = policyRevision;
        PolicyKey = policyKey;
        PolicyName = policyName;
        Stages = stages;
        RequestedById = requestedById;
        RequestedAt = requestedAt;
        StageStartedAt = requestedAt;
    }

    public Guid Id { get; private init; }

    public Guid WorkItemId { get; private init; }

    /// <summary>The policy and its revision when approval was requested; only an approval under the current revision counts.</summary>
    public Guid PolicyId { get; private init; }

    public int PolicyRevision { get; private init; }

    public string PolicyKey { get; private init; }

    public string PolicyName { get; private init; }

    public List<ApprovalStage> Stages { get; private init; }

    /// <summary>Index into <see cref="Stages"/> of the stage awaiting a decision; past the end once approved.</summary>
    public int CurrentStage { get; private set; }

    public ApprovalStatus Status { get; private set; }

    public Guid RequestedById { get; private init; }

    public string? RequestComment { get; private init; }

    public DateTimeOffset RequestedAt { get; private init; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>When the current stage began waiting; null for requests made before this was recorded (use <see cref="RequestedAt"/>).</summary>
    [AuditIgnore]
    public DateTimeOffset? StageStartedAt { get; private set; }

    /// <summary>When the current stage's approvers were last reminded; null if they haven't been.</summary>
    [AuditIgnore]
    public DateTimeOffset? LastRemindedAt { get; private set; }

    /// <summary>Reminders sent for the current stage.</summary>
    [AuditIgnore]
    public int RemindersSent { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    /// <summary>
    /// Records a reminder to the current stage's approvers if one is due: the stage (or the last reminder) has waited
    /// at least <paramref name="after"/>, and fewer than <paramref name="max"/> were sent. Returns whether to send it.
    /// </summary>
    public bool RemindIfDue(DateTimeOffset now, TimeSpan after, int max)
    {
        if (Status != ApprovalStatus.Pending || RemindersSent >= max || now - (LastRemindedAt ?? StageStartedAt ?? RequestedAt) < after)
        {
            return false;
        }

        LastRemindedAt = now;
        RemindersSent++;
        return true;
    }

    /// <summary>
    /// Records a verdict on the current stage: a rejection rejects the request, an approval moves to the next stage
    /// or, after the last, approves it. Returns false when the request isn't pending.
    /// </summary>
    public bool Apply(ApprovalVerdict verdict, DateTimeOffset at)
    {
        if (Status != ApprovalStatus.Pending)
        {
            return false;
        }

        if (verdict == ApprovalVerdict.Rejected)
        {
            Status = ApprovalStatus.Rejected;
            CompletedAt = at;
            return true;
        }

        CurrentStage++;
        (StageStartedAt, LastRemindedAt, RemindersSent) = (at, null, 0);
        if (CurrentStage >= Stages.Count)
        {
            Status = ApprovalStatus.Approved;
            CompletedAt = at;
        }

        return true;
    }

    /// <summary>
    /// Ends a pending request whose current stage has waited at least <paramref name="after"/> without a decision.
    /// Unapproved work stays blocked (it fails closed); the requester asks again. Returns whether it expired.
    /// </summary>
    public bool ExpireIfDue(DateTimeOffset now, TimeSpan after)
    {
        if (Status != ApprovalStatus.Pending || now - (StageStartedAt ?? RequestedAt) < after)
        {
            return false;
        }

        Status = ApprovalStatus.Expired;
        CompletedAt = now;
        return true;
    }

    public bool Cancel(DateTimeOffset at)
    {
        if (Status != ApprovalStatus.Pending)
        {
            return false;
        }

        Status = ApprovalStatus.Cancelled;
        CompletedAt = at;
        return true;
    }

    /// <summary>Voids a pending or approved request because what was approved has changed.</summary>
    public bool Supersede(DateTimeOffset at)
    {
        if (Status is not (ApprovalStatus.Pending or ApprovalStatus.Approved))
        {
            return false;
        }

        Status = ApprovalStatus.Superseded;
        CompletedAt = at;
        return true;
    }
}

/// <summary>Someone who may decide one stage of an approval, fixed when approval was requested.</summary>
public sealed class ApprovalApprover(Guid id, Guid approvalId, int stage, Guid personId)
{
    public Guid Id { get; private init; } = id;

    public Guid ApprovalId { get; private init; } = approvalId;

    public int Stage { get; private init; } = stage;

    public Guid PersonId { get; private init; } = personId;
}

/// <summary>A verdict given on one stage. Each approver decides a stage at most once.</summary>
[Audited("servicedesk.approval_decision")]
public sealed class ApprovalDecision(Guid id, Guid approvalId, int stage, Guid personId, ApprovalVerdict verdict, string? comment, DateTimeOffset decidedAt)
{
    public Guid Id { get; private init; } = id;

    public Guid ApprovalId { get; private init; } = approvalId;

    public int Stage { get; private init; } = stage;

    public Guid PersonId { get; private init; } = personId;

    public ApprovalVerdict Verdict { get; private init; } = verdict;

    public string? Comment { get; private init; } = comment;

    public DateTimeOffset DecidedAt { get; private init; } = decidedAt;
}
