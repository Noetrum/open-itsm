using Microsoft.EntityFrameworkCore;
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

    public static Task<ApprovalPolicy?> PolicyForAsync(ServiceDeskDbContext db, string coreTypeKey, string changeType, CancellationToken cancellationToken) =>
        db.ApprovalPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.IsActive && p.CoreTypeKey == coreTypeKey && p.ChangeType == changeType, cancellationToken);

    /// <summary>
    /// Why <paramref name="item"/> can't be saved as it is, or null. Only moving into an Active or Resolved status,
    /// or reclassifying the change while there, is checked: closing (cancelling) a change never needs approval.
    /// </summary>
    public static async Task<string?> RefusalAsync(
        ServiceDeskDbContext db, WorkItem item, string? previousStatus, string? previousChangeType, CancellationToken cancellationToken)
    {
        if (!ApprovalPolicyService.SupportedCoreTypes.Contains(item.CoreTypeKey) || !IsWorkStarted(item.StateCategory))
        {
            return null;
        }

        if (item.Status == previousStatus && item.ChangeType == previousChangeType)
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

        var approved = await db.Approvals.AnyAsync(
            a => a.WorkItemId == item.Id && a.Status == ApprovalStatus.Approved && a.PolicyKey == policy.Key, cancellationToken);
        return approved
            ? null
            : $"This {item.ChangeType} change needs approval ({policy.Name}) before work starts. Request approval and wait for it to be approved.";
    }
}
