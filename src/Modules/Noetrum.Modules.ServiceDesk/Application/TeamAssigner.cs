using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="LastAssignedAt">When they were last assigned a ticket of the team that is still theirs; null for never.</param>
internal sealed record AssignmentCandidate(Guid PersonId, int OpenItems, DateTimeOffset? LastAssignedAt);

/// <summary>
/// Gives a ticket routed to a team without an assignee to one of its members, when the team wants that. Only to people
/// who may work on it and haven't paused this. When nobody can take it, it waits in the queue as it would otherwise.
/// </summary>
/// <remarks>Two tickets arriving at the same moment can go to the same person. That evens out with the next ones, so nothing is locked.</remarks>
public sealed partial class TeamAssigner(
    ServiceDeskDbContext db,
    IContactDirectory contacts,
    IPersonPermissions permissions,
    TimeProvider timeProvider,
    ILogger<TeamAssigner> logger)
{
    /// <summary>Recorded as what set the assignee. Rule keys have no dashes, so no rule is called this.</summary>
    public const string RuleKey = "automatic-assignment";

    /// <summary>A larger team is skipped rather than assigned to whichever part of it was looked at.</summary>
    public const int MaxMembers = 200;

    /// <param name="item">A tracked item that was just routed to its team, and isn't saved yet.</param>
    public async Task AssignAsync(WorkItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.AssigneeId is not null || item.AssignmentGroupId is not { } group || item.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            return;
        }

        var mode = await db.TeamAssignments.AsNoTracking().Where(t => t.GroupId == group).Select(t => t.Mode).SingleOrDefaultAsync(cancellationToken);
        if (mode == AssignmentMode.Off)
        {
            return;
        }

        var members = await contacts.GetActiveMemberIdsAsync(group, MaxMembers + 1, cancellationToken);
        if (members.Count > MaxMembers)
        {
            LogTooLarge(logger, group, MaxMembers);
            return;
        }

        // Nobody handles their own request.
        var available = (await AvailableAsync(members, cancellationToken)).Where(id => id != item.RequesterId).ToList();
        if (Choose(mode, await CandidatesAsync(group, available, cancellationToken)) is not { } chosen)
        {
            LogNobody(logger, item.Id, group);
            return;
        }

        item.Assign(group, chosen.PersonId);
        db.AttributeToRule(item, "assigneeId", RuleKey);
        LogAssigned(logger, item.Id, chosen.PersonId, mode);
    }

    /// <summary>Those who may work on tickets assigned to them and haven't paused this.</summary>
    internal async Task<IReadOnlyList<Guid>> AvailableAsync(IReadOnlyCollection<Guid> members, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var paused = (await db.AssignmentPauses.AsNoTracking()
            .Where(p => members.Contains(p.PersonId) && (p.Until == null || p.Until > now))
            .Select(p => p.PersonId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var access = await permissions.GetAsync([.. members.Where(m => !paused.Contains(m))], cancellationToken);
        return [.. access.Where(a => CanWork(a.Value.Permissions)).Select(a => a.Key)];
    }

    internal static bool CanWork(EffectivePermissions permissions) =>
        permissions.ScopesFor(CorePermissions.WorkItemsUpdate).Any(s => s != PermissionScope.Own);

    internal async Task<IReadOnlyList<AssignmentCandidate>> CandidatesAsync(Guid group, IReadOnlyCollection<Guid> people, CancellationToken cancellationToken)
    {
        if (people.Count == 0)
        {
            return [];
        }

        var ids = people.Select(p => (Guid?)p).ToList();
        var assigned = db.WorkItems.AsNoTracking().Where(w => ids.Contains(w.AssigneeId));
        var open = await assigned
            .Where(w => w.StateCategory != StateCategory.Resolved && w.StateCategory != StateCategory.Closed)
            .GroupBy(w => w.AssigneeId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var last = await assigned
            .Where(w => w.AssignmentGroupId == group && w.AssignedAt != null)
            .GroupBy(w => w.AssigneeId!.Value)
            .Select(g => new { g.Key, At = g.Max(w => w.AssignedAt) })
            .ToDictionaryAsync(g => g.Key, g => g.At, cancellationToken);
        return [.. people.Select(p => new AssignmentCandidate(p, open.GetValueOrDefault(p), last.GetValueOrDefault(p)))];
    }

    internal static AssignmentCandidate? Choose(AssignmentMode mode, IEnumerable<AssignmentCandidate> candidates) =>
        candidates
            .OrderBy(c => mode == AssignmentMode.LeastOpen ? c.OpenItems : 0)
            .ThenBy(c => c.LastAssignedAt ?? DateTimeOffset.MinValue)
            .ThenBy(c => c.PersonId)
            .FirstOrDefault();

    [LoggerMessage(EventId = 4230, Level = LogLevel.Information, Message = "Work item {WorkItemId} assigned to {PersonId} automatically ({Mode})")]
    private static partial void LogAssigned(ILogger logger, Guid workItemId, Guid personId, AssignmentMode mode);

    [LoggerMessage(EventId = 4231, Level = LogLevel.Information, Message = "Work item {WorkItemId} stays in the queue of group {GroupId}: nobody can take it")]
    private static partial void LogNobody(ILogger logger, Guid workItemId, Guid groupId);

    [LoggerMessage(EventId = 4232, Level = LogLevel.Warning, Message = "Group {GroupId} has more than {Max} active members, so its work items aren't assigned automatically")]
    private static partial void LogTooLarge(ILogger logger, Guid groupId, int max);
}
