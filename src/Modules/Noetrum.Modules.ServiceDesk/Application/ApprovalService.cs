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
/// Approval of work items (changes) under the policy matching them. Requesting or cancelling needs
/// <c>workitems.update</c> on the item. Deciding needs <c>workitems.approve</c> and being one of the current
/// stage's approvers. Being an approver also lets someone see the approval and what it is for, even without read
/// access to the item. The people the change is for or that asked for approval are never its approvers
/// (separation of duties).
/// </summary>
public sealed partial class ApprovalService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    IContactDirectory contacts,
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
            if (actor.PersonId is not { } me || !actor.Permissions.Has(CorePermissions.WorkItemsApprove))
            {
                return WorkItemError.NotFound;
            }

            approvals = approvals.Where(a => db.ApprovalApprovers.Any(p => p.ApprovalId == a.Id && p.PersonId == me));
        }

        var list = await approvals.OrderByDescending(a => a.Id).Take(MaxApprovalsListed).ToListAsync(cancellationToken);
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
        if (actor.PersonId is not { } me || !actor.Permissions.Has(CorePermissions.WorkItemsApprove))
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
        var itemIds = pending.Select(a => a.WorkItemId).ToList();
        var items = await db.WorkItems.AsNoTracking().Where(w => itemIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, cancellationToken);
        var dtos = await ToDtosAsync(pending, actor, cancellationToken);
        return [.. dtos.Where(d => items.ContainsKey(d.WorkItemId)).Select(d => new PendingApprovalDto(d, Subject(items[d.WorkItemId])))];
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
            return WorkItemError.Invalid("workItemId", "Only changes go through approval.");
        }

        if (item.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            return WorkItemError.Conflict("The change is already resolved or closed.");
        }

        if (item.ChangeType is null)
        {
            return WorkItemError.Invalid("changeType", "Set the change type first: it decides which approval the change needs.");
        }

        var policy = await ApprovalGate.PolicyForAsync(db, item.CoreTypeKey, item.ChangeType, cancellationToken);
        if (policy is null)
        {
            return WorkItemError.Conflict($"No approval policy covers '{item.ChangeType}' changes, so this change needs no approval.");
        }

        if (await ApprovalGate.IsApprovedAsync(db, workItemId, policy, cancellationToken))
        {
            return WorkItemError.Conflict("The change is already approved.");
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment is { Length: > Approval.CommentMaxLength })
        {
            return WorkItemError.Invalid("comment", $"At most {Approval.CommentMaxLength} characters.");
        }

        var excluded = Involved(item, me);
        var approversByStage = new List<IReadOnlyList<Guid>>();
        for (var stage = 0; stage < policy.Stages.Count; stage++)
        {
            var (approvers, problem) = await ResolveApproversAsync(policy.Stages[stage], item, excluded, cancellationToken);
            if (problem is not null)
            {
                return WorkItemError.Invalid($"stages[{stage}]", problem);
            }

            approversByStage.Add(approvers);
        }

        var now = timeProvider.GetUtcNow();
        var approval = new Approval(OrderedIds.Next(now), workItemId, policy, me, comment, now);
        db.Approvals.Add(approval);
        for (var stage = 0; stage < approversByStage.Count; stage++)
        {
            foreach (var personId in approversByStage[stage])
            {
                db.ApprovalApprovers.Add(new ApprovalApprover(OrderedIds.Next(now), approval.Id, stage, personId));
            }
        }

        db.EnqueueEvent(WorkItemEvents.ApprovalRequested,
            new WorkItemEvents.ApprovalPayload(workItemId, approval.Id, item.TypeKey, nameof(ApprovalStatus.Pending), 0, approversByStage[0], me, me), now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict("Approval is already being requested for this change.");
        }

        var approverCount = approversByStage.Sum(a => a.Count);
        LogRequested(logger, approval.Id, workItemId, policy.Key, approverCount);
        return (await ToDtosAsync([approval], actor, cancellationToken))[0];
    }

    public async Task<WorkItemResult<ApprovalDto>> DecideAsync(Guid workItemId, Guid approvalId, DecideApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        if (actor.PersonId is not { } me || !actor.Permissions.Has(CorePermissions.WorkItemsApprove))
        {
            return WorkItemError.NotFound;
        }

        var approval = await db.Approvals.SingleOrDefaultAsync(a => a.Id == approvalId && a.WorkItemId == workItemId, cancellationToken);
        if (approval is null || !await db.ApprovalApprovers.AnyAsync(p => p.ApprovalId == approvalId && p.PersonId == me, cancellationToken))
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
        if (!await db.ApprovalApprovers.AnyAsync(p => p.ApprovalId == approvalId && p.Stage == stage && p.PersonId == me, cancellationToken))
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
        if (Involved(item, approval.RequestedById).Contains(me))
        {
            return WorkItemError.Forbidden("You are the change's requester, creator, assignee or the person it is for, so you can't approve it.");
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

    private async Task<(IReadOnlyList<Guid> Approvers, string? Problem)> ResolveApproversAsync(
        ApprovalStage stage, WorkItem item, HashSet<Guid> excluded, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> candidates;
        string from;
        switch (stage.Source)
        {
            case ApproverSource.AssignmentGroup:
                if (item.AssignmentGroupId is not { } groupId)
                {
                    return ([], $"{stage.Name} is given by the change's team: assign the change to a group first.");
                }

                candidates = await PeopleOnlyAsync(await contacts.GetActiveMemberIdsAsync(groupId, Approval.MaxApproversPerStage + excluded.Count, cancellationToken), cancellationToken);
                from = "the assigned group";
                break;
            case ApproverSource.TeamApprovers:
                if (item.AssignmentGroupId is not { } teamId)
                {
                    return ([], $"{stage.Name} is given by the change's team: assign the change to a group first.");
                }

                if (stage.ApproverGroupSuffix is not { } suffix || (await directory.GetGroupsAsync([teamId], cancellationToken)).GetValueOrDefault(teamId) is not { } team)
                {
                    return ([], $"{stage.Name} is given by the team's approvers group, which can't be found. Ask an administrator to check the approval policy.");
                }

                // The team's approvers group, by key: only its members decide, not everyone on the team.
                var approversKey = team.Key + suffix;
                if (await directory.FindGroupByKeyAsync(approversKey, cancellationToken) is not { } approversGroup)
                {
                    return ([], $"{stage.Name} is given by the team's approvers group '{approversKey}', which doesn't exist. Ask an administrator to create it and add the team's approvers.");
                }

                candidates = await PeopleOnlyAsync(await contacts.GetActiveMemberIdsAsync(approversGroup.Id, Approval.MaxApproversPerStage + excluded.Count, cancellationToken), cancellationToken);
                from = $"the group '{approversGroup.Name}'";
                break;
            case ApproverSource.Group:
                if (stage.GroupKey is null || await directory.FindGroupByKeyAsync(stage.GroupKey, cancellationToken) is not { } group)
                {
                    return ([], $"{stage.Name} is given by the group '{stage.GroupKey}', which doesn't exist. Ask an administrator to create it or change the approval policy.");
                }

                candidates = await PeopleOnlyAsync(await contacts.GetActiveMemberIdsAsync(group.Id, Approval.MaxApproversPerStage + excluded.Count, cancellationToken), cancellationToken);
                from = $"the group '{group.Name}'";
                break;
            case ApproverSource.Person:
                var people = stage.PersonId is { } personId ? await directory.GetPeopleAsync([personId], cancellationToken) : new Dictionary<Guid, PersonInfo>();
                candidates = [.. people.Values.Where(p => p.IsActive && p.Kind == PersonKind.Person).Select(p => p.Id)];
                from = "the person the policy names";
                break;
            default:
                // A source this version doesn't know: refuse rather than guess who may approve.
                return ([], $"{stage.Name} uses an approver source this version doesn't support.");
        }

        var approvers = candidates.Where(id => !excluded.Contains(id)).Take(Approval.MaxApproversPerStage).ToList();
        return approvers.Count == 0
            ? ([], $"No one can give {stage.Name}: {from} has no active members other than the people the change is for or who asked for approval.")
            : (approvers, null);
    }

    /// <summary>Who the change involves, and so may never approve it (separation of duties).</summary>
    private static HashSet<Guid> Involved(WorkItem item, Guid askedBy)
    {
        var involved = new HashSet<Guid> { askedBy, item.RequesterId, item.CreatedById };
        if (item.RequestedForId is { } requestedFor)
        {
            involved.Add(requestedFor);
        }

        if (item.AssigneeId is { } assignee)
        {
            involved.Add(assignee);
        }

        return involved;
    }

    /// <summary>Drops integrations' service accounts: approval is a person's judgement.</summary>
    private async Task<IReadOnlyList<Guid>> PeopleOnlyAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var people = await directory.GetPeopleAsync([.. ids], cancellationToken);
        return [.. ids.Where(id => people.TryGetValue(id, out var p) && p.IsActive && p.Kind == PersonKind.Person)];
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
        var canApprove = actor.Permissions.Has(CorePermissions.WorkItemsApprove);

        return [.. approvals.Select(a =>
        {
            var stages = a.Stages.Select((stage, index) => new ApprovalStageDto(
                stage.Key,
                stage.Name,
                stage.Source,
                StageStatus(a, index),
                [.. approvers.Where(p => p.ApprovalId == a.Id && p.Stage == index).Select(p => Person(p.PersonId)).OrderBy(p => p.DisplayName, StringComparer.CurrentCulture)],
                [.. decisions.Where(d => d.ApprovalId == a.Id && d.Stage == index).Select(d => new ApprovalDecisionDto(Person(d.PersonId), d.Verdict, d.Comment, d.DecidedAt))])).ToList();
            var canDecide = canApprove && a.Status == ApprovalStatus.Pending && actor.PersonId is { } me
                && approvers.Any(p => p.ApprovalId == a.Id && p.Stage == a.CurrentStage && p.PersonId == me)
                && !decisions.Any(d => d.ApprovalId == a.Id && d.PersonId == me);
            return new ApprovalDto(a.Id, a.WorkItemId, a.PolicyKey, a.PolicyName, a.Status, a.CurrentStage, stages, Person(a.RequestedById), a.RequestComment, a.RequestedAt, a.CompletedAt, canDecide);
        })];
    }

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

    private static ApprovalSubjectDto Subject(WorkItem w) => new(
        w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.Title, w.Description, w.Status, w.ChangeType, w.Risk, w.Impact,
        w.PlannedStartAt, w.PlannedEndAt, w.ImplementationPlan, w.BackoutPlan, w.TestPlan);

    private async Task<Actor> GetActorAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        var person = await currentPerson.GetAsync(cancellationToken);
        return person is null
            ? Actor.Nobody with { Permissions = caller.Permissions }
            : new Actor(person.Id, person.GroupIds, caller.Permissions);
    }

    [LoggerMessage(EventId = 4070, Level = LogLevel.Information, Message = "Approval {ApprovalId} requested for work item {WorkItemId} under policy {PolicyKey} with {ApproverCount} approvers")]
    private static partial void LogRequested(ILogger logger, Guid approvalId, Guid workItemId, string policyKey, int approverCount);

    [LoggerMessage(EventId = 4071, Level = LogLevel.Information, Message = "Approval {ApprovalId} of work item {WorkItemId}: stage {Stage} {Verdict}; approval now {Status}")]
    private static partial void LogDecided(ILogger logger, Guid approvalId, Guid workItemId, int stage, ApprovalVerdict verdict, ApprovalStatus status);

    [LoggerMessage(EventId = 4072, Level = LogLevel.Information, Message = "Approval {ApprovalId} of work item {WorkItemId} cancelled")]
    private static partial void LogCancelled(ILogger logger, Guid approvalId, Guid workItemId);
}
