using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Approval of work items (changes and catalog requests) under the policy that covers them. Requesting or cancelling
/// needs <c>workitems.update</c> on the item. Deciding needs being one of the current stage's approvers and
/// <c>workitems.approve</c>, except for a stage given by the requester's manager: there being named is enough. Being an approver also lets someone see the approval and what it is for, even without read
/// access to the item. The people the change is for or that asked for approval are never its approvers
/// (separation of duties).
/// </summary>
public sealed partial class ApprovalService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    ApprovalStarter starter,
    TimeProvider timeProvider,
    ILogger<ApprovalService> logger)
{
    public const int MaxApprovalsListed = 50;

    public async Task<WorkItemResult<IReadOnlyList<ApprovalDto>>> ListAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var readable = await db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead)).AnyAsync(w => w.Id == workItemId, cancellationToken);
        var approvals = db.Approvals.AsNoTracking().Where(a => a.WorkItemId == workItemId);
        if (!readable)
        {
            // Approvers see the approvals they're named on, nothing else of the item.
            if (actor.PersonId is not { } me)
            {
                return WorkItemError.NotFound;
            }

            approvals = approvals.Where(a => db.ApprovalApprovers.Any(p => p.ApprovalId == a.Id && p.PersonId == me));
        }

        var list = await approvals.OrderByDescending(a => a.Id).Take(MaxApprovalsListed).ToListAsync(cancellationToken);
        if (!readable)
        {
            var ids = list.Select(a => a.Id).ToList();
            var named = await db.ApprovalApprovers.AsNoTracking().Where(p => ids.Contains(p.ApprovalId) && p.PersonId == actor.PersonId).ToListAsync(cancellationToken);
            list = [.. list.Where(a => named.Any(p => p.ApprovalId == a.Id && MayApprove(actor, a, p.Stage)))];
        }

        if (!readable && list.Count == 0)
        {
            return WorkItemError.NotFound;
        }

        return new WorkItemResult<IReadOnlyList<ApprovalDto>>(await ToDtosAsync(list, actor, cancellationToken), null);
    }

    /// <summary>Approvals waiting for the caller's decision, oldest first, with what each is for.</summary>
    public async Task<IReadOnlyList<PendingApprovalDto>> ListMineAsync(CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        if (actor.PersonId is not { } me)
        {
            return [];
        }

        var pending = await db.Approvals.AsNoTracking()
            .Where(a => a.Status == ApprovalStatus.Pending)
            .Where(a => db.ApprovalApprovers.Any(p => p.ApprovalId == a.Id && p.Stage == a.CurrentStage && p.PersonId == me))
            .Where(a => !db.ApprovalDecisions.Any(d => d.ApprovalId == a.Id && d.PersonId == me))
            .OrderBy(a => a.Id)
            .Take(MaxApprovalsListed)
            .ToListAsync(cancellationToken);
        pending = [.. pending.Where(a => MayApprove(actor, a, a.CurrentStage))];
        if (pending.Count == 0)
        {
            return [];
        }

        var itemIds = pending.Select(a => a.WorkItemId).ToList();
        var items = await db.WorkItems.AsNoTracking().Where(w => itemIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, cancellationToken);
        var dtos = await ToDtosAsync(pending, actor, cancellationToken);
        var requests = await db.CatalogRequests.AsNoTracking().Where(r => itemIds.Contains(r.WorkItemId)).ToDictionaryAsync(r => r.WorkItemId, cancellationToken);
        var people = await directory.GetPeopleAsync([.. items.Values.SelectMany(w => new[] { w.RequesterId, w.RequestedForId ?? w.RequesterId }).Distinct()], cancellationToken);
        ApprovalPersonDto Person(Guid id) => new(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person");
        return [.. dtos.Where(d => items.ContainsKey(d.WorkItemId)).Select(d =>
            new PendingApprovalDto(d, Subject(items[d.WorkItemId], requests.GetValueOrDefault(d.WorkItemId), Person)))];
    }

    public async Task<WorkItemResult<ApprovalDto>> RequestAsync(Guid workItemId, RequestApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsUpdate))
            .SingleOrDefaultAsync(w => w.Id == workItemId, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        if (!ApprovalPolicyService.SupportedCoreTypes.Contains(item.CoreTypeKey))
        {
            return WorkItemError.Invalid("workItemId", "Only changes and service requests go through approval.");
        }

        var noun = ApprovalGate.Noun(item);
        if (item.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            return WorkItemError.Conflict($"The {noun} is already resolved or closed.");
        }

        if (item.CoreTypeKey == ApprovalGate.Change && item.ChangeType is null)
        {
            return WorkItemError.Invalid("changeType", "Set the change type first: it decides which approval the change needs.");
        }

        var policy = await ApprovalGate.PolicyForAsync(db, item, cancellationToken);
        if (policy is null)
        {
            if (item.CoreTypeKey == ApprovalGate.ServiceRequest && await ApprovalGate.RequestPolicyIdAsync(db, item.Id, cancellationToken) is not null)
            {
                return WorkItemError.Conflict("The approval policy this request was submitted under no longer exists, so it can't be approved. Close it and submit it again.");
            }

            return WorkItemError.Conflict(item.CoreTypeKey == ApprovalGate.Change
                ? $"No approval policy covers '{item.ChangeType}' changes, so this change needs no approval."
                : "This request's catalog item has no approval policy, so it needs no approval.");
        }

        if (await ApprovalGate.IsApprovedAsync(db, workItemId, policy, cancellationToken))
        {
            return WorkItemError.Conflict($"The {noun} is already approved.");
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment is { Length: > Approval.CommentMaxLength })
        {
            return WorkItemError.Invalid("comment", $"At most {Approval.CommentMaxLength} characters.");
        }

        var (approversByStage, problem) = await starter.ResolveAsync(policy, item, me, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var approval = starter.Add(policy, item, approversByStage, me, comment, timeProvider.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict($"Approval is already being requested for this {noun}.");
        }

        return (await ToDtosAsync([approval], actor, cancellationToken))[0];
    }

    public async Task<WorkItemResult<ApprovalDto>> DecideAsync(Guid workItemId, Guid approvalId, DecideApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        if (actor.PersonId is not { } me)
        {
            return WorkItemError.NotFound;
        }

        var approval = await db.Approvals.SingleOrDefaultAsync(a => a.Id == approvalId && a.WorkItemId == workItemId, cancellationToken);
        var myStages = approval is null ? [] : await db.ApprovalApprovers.Where(p => p.ApprovalId == approvalId && p.PersonId == me).Select(p => p.Stage).ToListAsync(cancellationToken);
        if (approval is null || !myStages.Any(s => MayApprove(actor, approval, s)))
        {
            return WorkItemError.NotFound;
        }

        if (request.Verdict is not { } verdict || !Enum.IsDefined(verdict))
        {
            return WorkItemError.Invalid("verdict", "Verdict must be Approved or Rejected.");
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment is { Length: > Approval.CommentMaxLength })
        {
            return WorkItemError.Invalid("comment", $"At most {Approval.CommentMaxLength} characters.");
        }

        if (verdict == ApprovalVerdict.Rejected && comment is null)
        {
            return WorkItemError.Invalid("comment", "Say why you're rejecting it, so the requester knows what to change.");
        }

        if (approval.Status != ApprovalStatus.Pending)
        {
            return WorkItemError.Conflict($"The approval is already {approval.Status.ToString().ToLowerInvariant()}.");
        }

        var stage = approval.CurrentStage;
        if (!myStages.Contains(stage) || !MayApprove(actor, approval, stage))
        {
            return WorkItemError.Forbidden("You aren't an approver of the stage awaiting a decision.");
        }

        // One person, one decision: someone in both the team and the CAB can't approve both stages.
        if (await db.ApprovalDecisions.AnyAsync(d => d.ApprovalId == approvalId && d.PersonId == me, cancellationToken))
        {
            return WorkItemError.Forbidden("You already decided an earlier stage of this approval; another approver has to decide this one.");
        }

        // The item may have changed hands since approval was requested: whoever is involved now can't decide.
        var item = await db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == workItemId, cancellationToken);
        if (ApprovalStarter.Involved(item, approval.RequestedById).Contains(me))
        {
            return WorkItemError.Forbidden($"You are the {ApprovalGate.Noun(item)}'s requester, creator, assignee or the person it is for, so you can't approve it.");
        }

        var now = timeProvider.GetUtcNow();
        db.ApprovalDecisions.Add(new ApprovalDecision(OrderedIds.Next(now), approvalId, stage, me, verdict, comment, now));
        approval.Apply(verdict, now);

        var typeKey = item.TypeKey;
        var next = approval.Status == ApprovalStatus.Pending
            ? await db.ApprovalApprovers.Where(p => p.ApprovalId == approvalId && p.Stage == approval.CurrentStage).Select(p => p.PersonId).ToListAsync(cancellationToken)
            : [];
        var payload = new WorkItemEvents.ApprovalPayload(workItemId, approvalId, typeKey, approval.Status.ToString(), approval.Status == ApprovalStatus.Rejected ? stage : approval.CurrentStage, next, me, approval.RequestedById);
        db.EnqueueEvent(WorkItemEvents.ApprovalDecided, payload, now);
        if (approval.Status != ApprovalStatus.Pending)
        {
            db.EnqueueEvent(WorkItemEvents.ApprovalCompleted, payload, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another approver decided the stage first; their decision stands.
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict("Someone else decided this stage a moment ago. Reload to see the approval now.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict("You already decided this stage.");
        }

        LogDecided(logger, approvalId, workItemId, stage, verdict, approval.Status);
        return (await ToDtosAsync([approval], actor, cancellationToken))[0];
    }

    public async Task<WorkItemResult<ApprovalDto>> CancelAsync(Guid workItemId, Guid approvalId, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsUpdate))
            .Where(w => w.Id == workItemId)
            .Select(w => new { w.TypeKey })
            .SingleOrDefaultAsync(cancellationToken);
        var approval = item is null ? null : await db.Approvals.SingleOrDefaultAsync(a => a.Id == approvalId && a.WorkItemId == workItemId, cancellationToken);
        if (approval is null)
        {
            return WorkItemError.NotFound;
        }

        var now = timeProvider.GetUtcNow();
        if (!approval.Cancel(now))
        {
            return WorkItemError.Conflict($"The approval is already {approval.Status.ToString().ToLowerInvariant()}.");
        }

        db.EnqueueEvent(WorkItemEvents.ApprovalCompleted,
            new WorkItemEvents.ApprovalPayload(workItemId, approvalId, item!.TypeKey, nameof(ApprovalStatus.Cancelled), approval.CurrentStage, [], actor.PersonId, approval.RequestedById), now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict("The approval changed a moment ago. Reload to see it now.");
        }

        LogCancelled(logger, approvalId, workItemId);
        return (await ToDtosAsync([approval], actor, cancellationToken))[0];
    }

    private async Task<IReadOnlyList<ApprovalDto>> ToDtosAsync(List<Approval> approvals, Actor actor, CancellationToken cancellationToken)
    {
        if (approvals.Count == 0)
        {
            return [];
        }

        var ids = approvals.Select(a => a.Id).ToList();
        var approvers = await db.ApprovalApprovers.AsNoTracking().Where(p => ids.Contains(p.ApprovalId)).ToListAsync(cancellationToken);
        var decisions = await db.ApprovalDecisions.AsNoTracking().Where(d => ids.Contains(d.ApprovalId)).OrderBy(d => d.Id).ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync(
            [.. approvers.Select(p => p.PersonId).Concat(decisions.Select(d => d.PersonId)).Concat(approvals.Select(a => a.RequestedById)).Distinct()], cancellationToken);
        ApprovalPersonDto Person(Guid id) => new(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person");

        return [.. approvals.Select(a =>
        {
            var stages = a.Stages.Select((stage, index) => new ApprovalStageDto(
                stage.Key,
                stage.Name,
                stage.Source,
                StageStatus(a, index),
                [.. approvers.Where(p => p.ApprovalId == a.Id && p.Stage == index).Select(p => Person(p.PersonId)).OrderBy(p => p.DisplayName, StringComparer.CurrentCulture)],
                [.. decisions.Where(d => d.ApprovalId == a.Id && d.Stage == index).Select(d => new ApprovalDecisionDto(Person(d.PersonId), d.Verdict, d.Comment, d.DecidedAt))])).ToList();
            var canDecide = a.Status == ApprovalStatus.Pending && MayApprove(actor, a, a.CurrentStage) && actor.PersonId is { } me
                && approvers.Any(p => p.ApprovalId == a.Id && p.Stage == a.CurrentStage && p.PersonId == me)
                && !decisions.Any(d => d.ApprovalId == a.Id && d.PersonId == me);
            return new ApprovalDto(a.Id, a.WorkItemId, a.PolicyKey, a.PolicyName, a.Status, a.CurrentStage, stages, Person(a.RequestedById), a.RequestComment, a.RequestedAt, a.CompletedAt, canDecide);
        })];
    }

    /// <summary>
    /// Whether the caller may decide a stage they're named on. An administrator recorded who manages whom and chose
    /// the policy, so a manager needs no permission beyond being named; for every other source it's required.
    /// </summary>
    private static bool MayApprove(Actor actor, Approval approval, int stage) =>
        actor.Permissions.Has(CorePermissions.WorkItemsApprove)
        || (stage < approval.Stages.Count && approval.Stages[stage].Source == ApproverSource.RequesterManager);

    private static string StageStatus(Approval approval, int index)
    {
        if (index < approval.CurrentStage)
        {
            return "Approved";
        }

        if (index > approval.CurrentStage)
        {
            return "Waiting";
        }

        return approval.Status switch
        {
            ApprovalStatus.Pending => "Pending",
            ApprovalStatus.Rejected => "Rejected",
            ApprovalStatus.Cancelled => "Cancelled",
            ApprovalStatus.Superseded => "Superseded",
            ApprovalStatus.Expired => "Expired",
            _ => "Approved",
        };
    }

    private static ApprovalSubjectDto Subject(WorkItem w, CatalogRequest? request, Func<Guid, ApprovalPersonDto> person) => new(
        w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.Title, w.Description, w.Status, w.ChangeType, w.Risk, w.Impact,
        w.PlannedStartAt, w.PlannedEndAt, w.ImplementationPlan, w.BackoutPlan, w.TestPlan, w.CoreTypeKey, person(w.RequesterId),
        w.RequestedForId is { } f ? person(f) : null, w.BusinessJustification, request is null ? null : CatalogRequestDto.From(request));

    private async Task<Actor> GetActorAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        var person = await currentPerson.GetAsync(cancellationToken);
        return person is null
            ? Actor.Nobody with { Permissions = caller.Permissions }
            : new Actor(person.Id, person.GroupIds, caller.Permissions);
    }

    [LoggerMessage(EventId = 4071, Level = LogLevel.Information, Message = "Approval {ApprovalId} of work item {WorkItemId}: stage {Stage} {Verdict}; approval now {Status}")]
    private static partial void LogDecided(ILogger logger, Guid approvalId, Guid workItemId, int stage, ApprovalVerdict verdict, ApprovalStatus status);

    [LoggerMessage(EventId = 4072, Level = LogLevel.Information, Message = "Approval {ApprovalId} of work item {WorkItemId} cancelled")]
    private static partial void LogCancelled(ILogger logger, Guid approvalId, Guid workItemId);
}
