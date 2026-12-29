using System.Text.Json.Nodes;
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
    public static bool IsWorkStarted(StateCategory category) => category is StateCategory.Active or StateCategory.Resolved;

    public const string Change = "change";
    public const string ServiceRequest = "service_request";
    public const string Task = "task";

    /// <summary>What to call the item in messages.</summary>
    public static string Noun(WorkItem item) => item.CoreTypeKey == Change ? "change" : "request";

    /// <summary>
    /// Fields approvers judge an item by. Changing one after approval was requested voids that approval: the
    /// approvers signed off on what they saw, not on what it became. Answers to a catalog item's questions can't
    /// change, and moving a request between teams is routine, so neither is listed for requests.
    /// </summary>
    private static readonly Dictionary<string, string[]> MaterialFields = new(StringComparer.Ordinal)
    {
        [Change] =
        [
            "title", "description", "assignmentGroupId", "changeType", "risk", "impact", "plannedStartAt", "plannedEndAt",
            "implementationPlan", "backoutPlan", "testPlan",
        ],
        [ServiceRequest] = ["description", "requestedForId", "businessJustification"],
    };

    /// <summary>Whether an edit changes what approvers judged (or would judge) the item by.</summary>
    public static bool IsMaterialEdit(string coreTypeKey, JsonObject previous, JsonObject current) =>
        MaterialFields.TryGetValue(coreTypeKey, out var fields) && fields.Any(f => !JsonNode.DeepEquals(previous[f], current[f]));

    /// <summary>
    /// Whether the item is approved under the policy. A change needs approval under the policy's current revision. A
    /// request keeps an approval given before the policy was edited: it met the rules in force when it was submitted.
    /// </summary>
    public static Task<bool> IsApprovedAsync(ServiceDeskDbContext db, Guid workItemId, ApprovalPolicy policy, CancellationToken cancellationToken) =>
        db.Approvals.AnyAsync(
            a => a.WorkItemId == workItemId && a.Status == ApprovalStatus.Approved && a.PolicyId == policy.Id
                && (policy.CoreTypeKey == ServiceRequest || a.PolicyRevision == policy.Revision),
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

    /// <summary>Withdraws the item's pending approval as it closes, so nobody is asked to decide something that's over.</summary>
    public static async Task CancelPendingAsync(ServiceDeskDbContext db, WorkItem item, Guid? actorId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var pending = await db.Approvals.Where(a => a.WorkItemId == item.Id && a.Status == ApprovalStatus.Pending).ToListAsync(cancellationToken);
        foreach (var approval in pending.Where(a => a.Cancel(at)))
        {
            db.EnqueueEvent(WorkItemEvents.ApprovalCompleted,
                new WorkItemEvents.ApprovalPayload(item.Id, approval.Id, item.TypeKey, nameof(ApprovalStatus.Cancelled), approval.CurrentStage, [], actorId, approval.RequestedById), at);
        }
    }

    /// <summary>
    /// The policy covering the item: the active one for a change's type, or the one a catalog request was submitted
    /// under (even if since deactivated, so deactivating a policy never lets waiting requests through).
    /// </summary>
    public static async Task<ApprovalPolicy?> PolicyForAsync(ServiceDeskDbContext db, WorkItem item, CancellationToken cancellationToken)
    {
        if (item.CoreTypeKey == ServiceRequest)
        {
            return await RequestPolicyIdAsync(db, item.Id, cancellationToken) is { } id
                ? await db.ApprovalPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
                : null;
        }

        return await db.ApprovalPolicies.AsNoTracking()
            .SingleOrDefaultAsync(p => p.IsActive && p.CoreTypeKey == item.CoreTypeKey && p.ChangeType == item.ChangeType, cancellationToken);
    }

    /// <summary>The policy a request was submitted under, or null when it needs no approval.</summary>
    internal static Task<Guid?> RequestPolicyIdAsync(ServiceDeskDbContext db, Guid workItemId, CancellationToken cancellationToken) =>
        db.CatalogRequests.Where(r => r.WorkItemId == workItemId).Select(r => r.ApprovalPolicyId).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Why <paramref name="item"/> can't be saved as it is, or null. Only moving into an Active or Resolved status,
    /// or editing the change materially while there, is checked: closing (cancelling) a change never needs approval.
    /// <paramref name="materialEdit"/> means this save voids the current approval, so it doesn't count.
    /// </summary>
    public static async Task<string?> RefusalAsync(
        ServiceDeskDbContext db, WorkItem item, string? previousStatus, bool materialEdit, CancellationToken cancellationToken)
    {
        if (item.CoreTypeKey == Task)
        {
            return previousStatus is not null && item.Status != previousStatus && IsWorkStarted(item.StateCategory)
                ? await TaskRefusalAsync(db, item.Id, cancellationToken)
                : null;
        }

        if (!ApprovalPolicyService.SupportedCoreTypes.Contains(item.CoreTypeKey) || !IsWorkStarted(item.StateCategory))
        {
            return null;
        }

        if (item.Status == previousStatus && !materialEdit)
        {
            return null;
        }

        if (item.CoreTypeKey == ServiceRequest)
        {
            return await RequestRefusalAsync(db, item, previousStatus, materialEdit, cancellationToken);
        }

        if (item.ChangeType is null)
        {
            // Unclassified changes could dodge every policy, so they don't start until someone classifies them.
            return await db.ApprovalPolicies.AnyAsync(p => p.IsActive && p.CoreTypeKey == item.CoreTypeKey, cancellationToken)
                ? "Set the change type before work starts: it decides whether the change needs approval."
                : null;
        }

        var policy = await PolicyForAsync(db, item, cancellationToken);
        if (policy is null)
        {
            return null;
        }

        if (!materialEdit && await IsApprovedAsync(db, item.Id, policy, cancellationToken))
        {
            return null;
        }

        return previousStatus is not null && materialEdit && item.Status == previousStatus
            ? $"This {item.ChangeType} change is under way as approved. To change its title, description, plan, window, risk, type or team, move it back to a status before work starts, edit it, and request approval again."
            : $"This {item.ChangeType} change needs approval ({policy.Name}) before work starts. Request approval and wait for it to be approved.";
    }

    internal static Task<bool> IsRequestApprovedAsync(ServiceDeskDbContext db, Guid requestId, Guid policyId, CancellationToken cancellationToken) =>
        db.Approvals.AnyAsync(a => a.WorkItemId == requestId && a.Status == ApprovalStatus.Approved && a.PolicyId == policyId, cancellationToken);

    /// <summary>A request edited after approval needs it again, so its fulfilment task can't go ahead meanwhile.</summary>
    private static async Task<string?> TaskRefusalAsync(ServiceDeskDbContext db, Guid taskId, CancellationToken cancellationToken)
    {
        var requestId = await db.FulfilmentSteps.Where(s => s.TaskId == taskId).Select(s => (Guid?)s.WorkItemId).FirstOrDefaultAsync(cancellationToken);
        return requestId is { } id && await RequestPolicyIdAsync(db, id, cancellationToken) is { } policyId && !await IsRequestApprovedAsync(db, id, policyId, cancellationToken)
            ? "The request this task is for changed after it was approved and needs approval again before work continues."
            : null;
    }

    private static async Task<string?> RequestRefusalAsync(ServiceDeskDbContext db, WorkItem item, string? previousStatus, bool materialEdit, CancellationToken cancellationToken)
    {
        if (await RequestPolicyIdAsync(db, item.Id, cancellationToken) is not { } policyId)
        {
            return null;
        }

        if (!materialEdit && await IsRequestApprovedAsync(db, item.Id, policyId, cancellationToken))
        {
            return null;
        }

        return previousStatus is not null && materialEdit && item.Status == previousStatus
            ? "This request is under way as approved. To change its description, justification or who it is for, move it back to a status before work starts, edit it, and request approval again."
            : "This request needs approval before work starts. Wait for it to be approved, or request approval again if it was withdrawn, changed or expired.";
    }
}
