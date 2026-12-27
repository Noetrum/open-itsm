using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Works out who approves an item under a policy and starts the approval. Shared by asking for approval and by
/// submitting a catalog request, so both follow the same rules. Callers check access and save.
/// </summary>
public sealed partial class ApprovalStarter(ServiceDeskDbContext db, IDirectory directory, IContactDirectory contacts, ILogger<ApprovalStarter> logger)
{
    /// <summary>How far up a reporting line to look for a manager who isn't involved in the item.</summary>
    private const int MaxManagerLevels = 10;

    /// <summary>
    /// The approvers of every stage, or why the approval can't start: every stage needs someone able to give it, and
    /// nobody gives two. A second manager stage therefore goes to the next manager up.
    /// </summary>
    internal async Task<(IReadOnlyList<IReadOnlyList<Guid>> ApproversByStage, WorkItemError? Error)> ResolveAsync(
        ApprovalPolicy policy, WorkItem item, Guid askedBy, CancellationToken cancellationToken)
    {
        var excluded = Involved(item, askedBy);
        var managersAsked = new HashSet<Guid>();
        var approversByStage = new List<IReadOnlyList<Guid>>();
        for (var stage = 0; stage < policy.Stages.Count; stage++)
        {
            var isManagerStage = policy.Stages[stage].Source == ApproverSource.RequesterManager;
            var (approvers, problem) = await ResolveStageAsync(policy.Stages[stage], item, isManagerStage ? [.. excluded, .. managersAsked] : excluded, cancellationToken);
            if (isManagerStage)
            {
                managersAsked.UnionWith(approvers);
            }

            if (problem is null && !CanAllBeGiven([.. approversByStage, approvers]))
            {
                problem = $"No one is left to give {policy.Stages[stage].Name}: each person can give only one stage, and the people who could give it are needed for an earlier one. Ask an administrator to check the approval policy.";
            }

            if (problem is not null)
            {
                LogCantStart(logger, policy.Key, item.Id, policy.Stages[stage].Key);
                return ([], WorkItemError.Invalid($"stages[{stage}]", problem));
            }

            approversByStage.Add(approvers);
        }

        return (approversByStage, null);
    }

    /// <summary>Whether every stage can be given by a different person (a matching of stages to people).</summary>
    internal static bool CanAllBeGiven(IReadOnlyList<IReadOnlyList<Guid>> approversByStage)
    {
        var stageOf = new Dictionary<Guid, int>();

        // Gives the stage to someone free, or to someone whose own stage can move to another person.
        bool Assign(int stage, HashSet<Guid> tried)
        {
            foreach (var person in approversByStage[stage].Where(tried.Add))
            {
                if (!stageOf.TryGetValue(person, out var taken) || Assign(taken, tried))
                {
                    stageOf[person] = stage;
                    return true;
                }
            }

            return false;
        }

        return Enumerable.Range(0, approversByStage.Count).All(stage => Assign(stage, []));
    }

    /// <summary>Adds the approval, its approvers and its event to the context, to be saved by the caller.</summary>
    internal Approval Add(ApprovalPolicy policy, WorkItem item, IReadOnlyList<IReadOnlyList<Guid>> approversByStage, Guid askedBy, string? comment, DateTimeOffset now)
    {
        var approval = new Approval(OrderedIds.Next(now), item.Id, policy, askedBy, comment, now);
        db.Approvals.Add(approval);
        for (var stage = 0; stage < approversByStage.Count; stage++)
        {
            foreach (var personId in approversByStage[stage])
            {
                db.ApprovalApprovers.Add(new ApprovalApprover(OrderedIds.Next(now), approval.Id, stage, personId));
            }
        }

        db.EnqueueEvent(WorkItemEvents.ApprovalRequested,
            new WorkItemEvents.ApprovalPayload(item.Id, approval.Id, item.TypeKey, nameof(ApprovalStatus.Pending), 0, approversByStage[0], askedBy, askedBy), now);
        var approverCount = approversByStage.Sum(a => a.Count);
        LogRequested(logger, approval.Id, item.Id, policy.Key, approverCount);
        return approval;
    }

    private async Task<(IReadOnlyList<Guid> Approvers, string? Problem)> ResolveStageAsync(
        ApprovalStage stage, WorkItem item, HashSet<Guid> excluded, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> candidates;
        string from;
        var noun = ApprovalGate.Noun(item);
        switch (stage.Source)
        {
            case ApproverSource.AssignmentGroup:
                if (item.AssignmentGroupId is not { } groupId)
                {
                    return ([], $"{stage.Name} is given by the team doing the work: assign the {noun} to a group first.");
                }

                candidates = await PeopleOnlyAsync(await contacts.GetActiveMemberIdsAsync(groupId, Approval.MaxApproversPerStage + excluded.Count, cancellationToken), cancellationToken);
                from = "the assigned group";
                break;
            case ApproverSource.TeamApprovers:
                if (item.AssignmentGroupId is not { } teamId)
                {
                    return ([], $"{stage.Name} is given by the team doing the work: assign the {noun} to a group first.");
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
            case ApproverSource.RequesterManager:
                return await ManagerAsync(stage, item, excluded, cancellationToken);
            default:
                // A source this version doesn't know: refuse rather than guess who may approve.
                return ([], $"{stage.Name} uses an approver source this version doesn't support.");
        }

        var approvers = candidates.Where(id => !excluded.Contains(id)).Take(Approval.MaxApproversPerStage).ToList();
        return approvers.Count == 0
            ? ([], $"No one can give {stage.Name}: {from} has no active members other than the people the {noun} is for or who asked for approval.")
            : (approvers, null);
    }

    /// <summary>Who the item involves, and so may never approve it (separation of duties).</summary>
    internal static HashSet<Guid> Involved(WorkItem item, Guid askedBy)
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

    /// <summary>
    /// The manager of the person the item is for. A manager involved in the item can't approve it, so their own
    /// manager is asked instead. A missing or inactive manager stops the approval rather than skipping the stage.
    /// </summary>
    private async Task<(IReadOnlyList<Guid> Approvers, string? Problem)> ManagerAsync(
        ApprovalStage stage, WorkItem item, HashSet<Guid> excluded, CancellationToken cancellationToken)
    {
        var current = item.RequestedForId ?? item.RequesterId;
        for (var level = 0; level < MaxManagerLevels; level++)
        {
            if (await directory.GetManagerAsync(current, cancellationToken) is not { } manager)
            {
                return ([], level == 0
                    ? $"{stage.Name} is given by the manager of the person this is for, and none is recorded for them. Ask an administrator to set their manager."
                    : $"{stage.Name} is given by the manager of the person this is for, who is involved in it or already gives another stage, and that manager has no manager recorded to ask instead. Ask an administrator to set one.");
            }

            if (!manager.IsActive || manager.Kind != PersonKind.Person)
            {
                return ([], $"{stage.Name} is given by the manager of the person this is for, but {manager.DisplayName} is no longer active. Ask an administrator to update the manager.");
            }

            if (!excluded.Contains(manager.Id))
            {
                return ([manager.Id], null);
            }

            current = manager.Id;
        }

        return ([], $"No one can give {stage.Name}: every manager of the person this is for is involved in it or already gives another stage.");
    }

    [LoggerMessage(EventId = 4070, Level = LogLevel.Information, Message = "Approval {ApprovalId} requested for work item {WorkItemId} under policy {PolicyKey} with {ApproverCount} approvers")]
    private static partial void LogRequested(ILogger logger, Guid approvalId, Guid workItemId, string policyKey, int approverCount);

    [LoggerMessage(EventId = 4073, Level = LogLevel.Warning, Message = "Approval under policy {PolicyKey} can't start for work item {WorkItemId}: stage {StageKey} has no one to give it")]
    private static partial void LogCantStart(ILogger logger, string policyKey, Guid workItemId, string stageKey);
}
