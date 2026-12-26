using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Keeps changes that need approval from starting work without it. It runs on every save of a work item, from the
/// API, rules and automation alike, so nothing goes around it.
/// </summary>
internal static class ApprovalGate
{
    /// <summary>The state categories that mean work has started (or finished).</summary>
    private static bool IsWorkStarted(StateCategory category) => category is StateCategory.Active or StateCategory.Resolved;

    /// <summary>
    /// Fields approvers judge a change by. Changing one after approval was requested voids that approval: the
    /// approvers signed off on what they saw, not on what it became.
    /// </summary>
    public static readonly IReadOnlySet<string> MaterialFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "description", "assignmentGroupId", "changeType", "risk", "impact", "plannedStartAt", "plannedEndAt",
        "implementationPlan", "backoutPlan", "testPlan",
    };

    /// <summary>Whether the change has an approval under the policy's current revision.</summary>
    public static Task<bool> IsApprovedAsync(ServiceDeskDbContext db, Guid workItemId, ApprovalPolicy policy, CancellationToken cancellationToken) =>
        db.Approvals.AnyAsync(
            a => a.WorkItemId == workItemId && a.Status == ApprovalStatus.Approved && a.PolicyId == policy.Id && a.PolicyRevision == policy.Revision,
            cancellationToken);

    /// <summary>Voids the item's pending and approved requests after a material edit; returns how many.</summary>
    public static async Task<int> SupersedeAsync(ServiceDeskDbContext db, WorkItem item, Guid? actorId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var open = await db.Approvals
            .Where(a => a.WorkItemId == item.Id && (a.Status == ApprovalStatus.Pending || a.Status == ApprovalStatus.Approved))
            .ToListAsync(cancellationToken);
        foreach (var approval in open.Where(a => a.Supersede(at)))
        {
            db.EnqueueEvent(WorkItemEvents.ApprovalCompleted,
                new WorkItemEvents.ApprovalPayload(item.Id, approval.Id, item.TypeKey, nameof(ApprovalStatus.Superseded), approval.CurrentStage, [], actorId, approval.RequestedById), at);
        }

        return open.Count;
    }

    public static Task<ApprovalPolicy?> PolicyForAsync(ServiceDeskDbContext db, string coreTypeKey, string changeType, CancellationToken cancellationToken) =>
        db.ApprovalPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.IsActive && p.CoreTypeKey == coreTypeKey && p.ChangeType == changeType, cancellationToken);

    /// <summary>
    /// Why <paramref name="item"/> can't be saved as it is, or null. Only moving into an Active or Resolved status,
    /// or editing the change materially while there, is checked: closing (cancelling) a change never needs approval.
    /// <paramref name="materialEdit"/> means this save voids the current approval, so it doesn't count.
    /// </summary>
    public static async Task<string?> RefusalAsync(
        ServiceDeskDbContext db, WorkItem item, string? previousStatus, bool materialEdit, CancellationToken cancellationToken)
    {
        if (!ApprovalPolicyService.SupportedCoreTypes.Contains(item.CoreTypeKey) || !IsWorkStarted(item.StateCategory))
        {
            return null;
        }

        if (item.Status == previousStatus && !materialEdit)
        {
            return null;
        }

        if (item.ChangeType is null)
        {
            // Unclassified changes could dodge every policy, so they don't start until someone classifies them.
            return await db.ApprovalPolicies.AnyAsync(p => p.IsActive && p.CoreTypeKey == item.CoreTypeKey, cancellationToken)
                ? "Set the change type before work starts: it decides whether the change needs approval."
                : null;
        }

        var policy = await PolicyForAsync(db, item.CoreTypeKey, item.ChangeType, cancellationToken);
        if (policy is null)
        {
            return null;
        }

        if (!materialEdit && await IsApprovedAsync(db, item.Id, policy, cancellationToken))
        {
            return null;
        }

        return previousStatus is not null && materialEdit && item.Status == previousStatus
            ? $"This {item.ChangeType} change is under way as approved. To change its plan, window, risk, type or team, move it back to a status before work starts, edit it, and request approval again."
            : $"This {item.ChangeType} change needs approval ({policy.Name}) before work starts. Request approval and wait for it to be approved.";
    }
}
