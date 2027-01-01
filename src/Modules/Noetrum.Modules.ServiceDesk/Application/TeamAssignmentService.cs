using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed record TeamAssignmentDto(GroupRefDto Group, AssignmentMode Mode);

public sealed record SetTeamAssignmentRequest(AssignmentMode Mode);

/// <param name="Until">When it ends by itself; null when it has to be ended.</param>
public sealed record AssignmentPauseDto(bool IsPaused, DateTimeOffset? Until);

/// <param name="Until">Left out, it lasts until it's ended.</param>
public sealed record PauseAssignmentRequest(DateTimeOffset? Until = null);

/// <param name="CanWork">Their roles let them work on tickets assigned to them. Someone who never signed in may have to do that first.</param>
/// <param name="OpenItems">Their open work items, in any team.</param>
public sealed record TeamMemberDto(Guid PersonId, string DisplayName, bool CanWork, AssignmentPauseDto Pause, int OpenItems);

/// <summary>Which teams assign their tickets automatically (<c>queues.manage</c>), and who takes no part for now.</summary>
public sealed partial class TeamAssignmentService(
    ServiceDeskDbContext db,
    TeamAssigner assigner,
    IDirectory directory,
    IContactDirectory contacts,
    Noetrum.Authorization.IPersonPermissions permissions,
    ICurrentPerson currentPerson,
    TimeProvider timeProvider,
    ILogger<TeamAssignmentService> logger)
{
    /// <summary>The teams that assign automatically.</summary>
    public async Task<IReadOnlyList<TeamAssignmentDto>> ListAsync(CancellationToken cancellationToken)
    {
        var teams = await db.TeamAssignments.AsNoTracking().ToListAsync(cancellationToken);
        var groups = await directory.GetGroupsAsync([.. teams.Select(t => t.GroupId)], cancellationToken);
        return
        [
            .. teams.Where(t => groups.ContainsKey(t.GroupId))
                .Select(t => new TeamAssignmentDto(ToRef(groups[t.GroupId]), t.Mode))
                .OrderBy(t => t.Group.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    public async Task<WorkItemResult<TeamAssignmentDto>> SetAsync(Guid groupId, SetTeamAssignmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((await directory.GetGroupsAsync([groupId], cancellationToken)).GetValueOrDefault(groupId) is not { } group)
        {
            return WorkItemError.Missing("This group doesn't exist.");
        }

        if (!Enum.IsDefined(request.Mode))
        {
            return WorkItemError.Invalid("mode", "Choose off, in turn or least open.");
        }

        var now = timeProvider.GetUtcNow();
        var team = await db.TeamAssignments.SingleOrDefaultAsync(t => t.GroupId == groupId, cancellationToken);
        if (request.Mode == AssignmentMode.Off)
        {
            db.TeamAssignments.RemoveRange(team is null ? [] : [team]);
        }
        else if (team is null)
        {
            db.TeamAssignments.Add(new TeamAssignment(groupId, request.Mode, now));
        }
        else
        {
            team.Use(request.Mode, now);
        }

        if (await SaveAsync(cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogSet(logger, groupId, request.Mode);
        return new TeamAssignmentDto(ToRef(group), request.Mode);
    }

    /// <summary>A team's active members, and whether each would be assigned tickets.</summary>
    public async Task<WorkItemResult<IReadOnlyList<TeamMemberDto>>> ListMembersAsync(Guid groupId, CancellationToken cancellationToken)
    {
        if (!(await directory.GetGroupsAsync([groupId], cancellationToken)).ContainsKey(groupId))
        {
            return WorkItemError.Missing("This group doesn't exist.");
        }

        var members = await contacts.GetActiveMemberIdsAsync(groupId, TeamAssigner.MaxMembers + 1, cancellationToken);
        if (members.Count > TeamAssigner.MaxMembers)
        {
            return WorkItemError.Conflict($"This group has more than {TeamAssigner.MaxMembers} members, so its tickets can't be assigned automatically.");
        }

        var people = await directory.GetPeopleAsync(members, cancellationToken);
        var access = await permissions.GetAsync(members, cancellationToken);
        var pauses = await db.AssignmentPauses.AsNoTracking().Where(p => members.Contains(p.PersonId)).ToDictionaryAsync(p => p.PersonId, cancellationToken);
        var work = (await assigner.CandidatesAsync(groupId, members, cancellationToken)).ToDictionary(c => c.PersonId, c => c.OpenItems);
        return people.Values
            .Where(p => p.Kind == PersonKind.Person)
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(p => new TeamMemberDto(
                p.Id, p.DisplayName, access.TryGetValue(p.Id, out var may) && TeamAssigner.CanWork(may.Permissions), ToDto(pauses.GetValueOrDefault(p.Id)), work.GetValueOrDefault(p.Id)))
            .ToList();
    }

    public async Task<AssignmentPauseDto> GetMyPauseAsync(CancellationToken cancellationToken) =>
        (await currentPerson.GetAsync(cancellationToken))?.Id is { } me
            ? ToDto(await db.AssignmentPauses.AsNoTracking().SingleOrDefaultAsync(p => p.PersonId == me, cancellationToken))
            : ToDto(null);

    public async Task<WorkItemResult<AssignmentPauseDto>> PauseMineAsync(PauseAssignmentRequest request, CancellationToken cancellationToken) =>
        await currentPerson.GetAsync(cancellationToken) is { Kind: PersonKind.Person, Id: var me }
            ? await PauseAsync(me, request, cancellationToken)
            : WorkItemError.Forbidden("Only people are assigned work items.");

    public async Task<WorkItemResult<AssignmentPauseDto>> ResumeMineAsync(CancellationToken cancellationToken) =>
        await currentPerson.GetAsync(cancellationToken) is { } me ? await ResumeAsync(me.Id, cancellationToken) : ToDto(null);

    public async Task<WorkItemResult<AssignmentPauseDto>> PauseAsync(Guid personId, PauseAssignmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((await directory.GetPeopleAsync([personId], cancellationToken)).GetValueOrDefault(personId) is not { Kind: PersonKind.Person, IsActive: true })
        {
            return WorkItemError.Missing("This person doesn't exist or isn't active.");
        }

        var now = timeProvider.GetUtcNow();
        if (request.Until <= now)
        {
            return WorkItemError.Invalid("until", "Choose a time that's still to come.");
        }

        var until = request.Until?.ToUniversalTime();
        if (await db.AssignmentPauses.SingleOrDefaultAsync(p => p.PersonId == personId, cancellationToken) is { } pause)
        {
            pause.ChangeEnd(until);
        }
        else
        {
            pause = new AssignmentPause(personId, until, now);
            db.AssignmentPauses.Add(pause);
        }

        if (await SaveAsync(cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogPaused(logger, personId, until);
        return ToDto(pause);
    }

    public async Task<WorkItemResult<AssignmentPauseDto>> ResumeAsync(Guid personId, CancellationToken cancellationToken)
    {
        if (await db.AssignmentPauses.SingleOrDefaultAsync(p => p.PersonId == personId, cancellationToken) is { } pause)
        {
            db.AssignmentPauses.Remove(pause);
            if (await SaveAsync(cancellationToken) is { } conflict)
            {
                return conflict;
            }

            LogResumed(logger, personId);
        }

        return ToDto(null);
    }

    private AssignmentPauseDto ToDto(AssignmentPause? pause) =>
        pause is not null && (pause.Until is null || pause.Until > timeProvider.GetUtcNow()) ? new(true, pause.Until) : new(false, null);

    private static GroupRefDto ToRef(GroupInfo group) => new(group.Id, group.Key, group.Name);

    /// <summary>Two people changing the same thing at once: the first one wins, and the other hears about it.</summary>
    private async Task<WorkItemError?> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.IsUniqueViolation())
        {
            return WorkItemError.Conflict("Someone else changed this at the same moment. Load it again and retry.");
        }
    }

    [LoggerMessage(EventId = 4235, Level = LogLevel.Information, Message = "Automatic assignment of group {GroupId} is now {Mode}")]
    private static partial void LogSet(ILogger logger, Guid groupId, AssignmentMode mode);

    [LoggerMessage(EventId = 4236, Level = LogLevel.Information, Message = "Automatic assignment to {PersonId} paused until {Until}")]
    private static partial void LogPaused(ILogger logger, Guid personId, DateTimeOffset? until);

    [LoggerMessage(EventId = 4237, Level = LogLevel.Information, Message = "Automatic assignment to {PersonId} resumed")]
    private static partial void LogResumed(ILogger logger, Guid personId);
}
