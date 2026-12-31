using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;
using Group = Noetrum.Modules.People.Domain.Group;

namespace Noetrum.Modules.People.Application;

public sealed partial class PeopleService(
    PeopleDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IPrivilegedGroups privilegedGroups,
    TimeProvider timeProvider,
    ILogger<PeopleService> logger)
{
    public const int DefaultSearchLimit = 20;
    public const int MaxSearchLimit = 50;
    public const int MaxNames = 100;

    public async Task<PeopleResult<PersonDetailDto>> GetMeAsync(CancellationToken cancellationToken)
    {
        var me = await currentPerson.GetAsync(cancellationToken);
        if (me is null)
        {
            return PeopleError.NotFound("No person record for this caller.");
        }

        return (await GetPersonDetailAsync(me.Id, includeEmail: true, cancellationToken))!;
    }

    public async Task<PeopleResult<IReadOnlyList<PersonDto>>> SearchAsync(string? search, int? limit, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultSearchLimit;
        if (take is < 1 or > MaxSearchLimit)
        {
            return PeopleError.Invalid("limit", $"Limit must be between 1 and {MaxSearchLimit}.");
        }

        var includeEmail = await CanSeeEmailAsync(cancellationToken);
        var people = db.Persons.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            // Display name only: searching by email would reveal addresses to callers who can't see them.
            var pattern = $"%{TextMatching.EscapeLike(search.Trim())}%";
            people = people.WhereLikeIgnoringCase(db.Database, p => p.DisplayName, pattern);
        }

        return await people
            .OrderBy(p => p.DisplayName).ThenBy(p => p.Id)
            .Take(take)
            .Select(p => new PersonDto(p.Id, p.DisplayName, includeEmail ? p.Email : null, p.Kind, p.IsActive))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The names of these people, for showing many at once. Ids nobody has are left out.</summary>
    public async Task<PeopleResult<IReadOnlyList<PersonNameDto>>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count is 0 or > MaxNames)
        {
            return PeopleError.Invalid("id", $"Send between 1 and {MaxNames} ids.");
        }

        return await db.Persons.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .OrderBy(p => p.Id)
            .Select(p => new PersonNameDto(p.Id, p.DisplayName))
            .ToListAsync(cancellationToken);
    }

    public async Task<PeopleResult<PersonDetailDto>> GetPersonAsync(Guid id, CancellationToken cancellationToken)
    {
        var includeEmail = await CanSeeEmailAsync(cancellationToken) || (await currentPerson.GetAsync(cancellationToken))?.Id == id;
        var person = await GetPersonDetailAsync(id, includeEmail, cancellationToken);
        return person is null ? PeopleError.NotFound("Person not found.") : person;
    }

    /// <summary>
    /// Sets or clears who someone reports to. Approval policies can route to a person's manager, so nobody may set
    /// their own manager or make themselves someone's manager (separation of duties).
    /// </summary>
    public async Task<PeopleResult<bool>> SetManagerAsync(Guid personId, Guid? managerId, CancellationToken cancellationToken)
    {
        var me = await currentPerson.GetAsync(cancellationToken);
        if (me is null || me.Id == personId || me.Id == managerId)
        {
            LogManagerDenied(logger, personId);
            return PeopleError.Forbidden("You can't change your own manager or make yourself someone's manager. Ask another administrator.");
        }

        var person = await db.Persons.SingleOrDefaultAsync(p => p.Id == personId, cancellationToken);
        if (person is null)
        {
            return PeopleError.NotFound("Person not found.");
        }

        if (person.Kind != PersonKind.Person)
        {
            return PeopleError.Invalid("managerId", "Integrations don't have managers.");
        }

        if (managerId is { } manager && await ReportingLines.ProblemAsync(db, personId, manager, cancellationToken) is { } problem)
        {
            return PeopleError.Invalid("managerId", problem);
        }

        // Naming the manager the directory gave makes it the administrator's choice, as with group memberships.
        if (person.ManagerId == managerId && !person.ManagerFromDirectory)
        {
            return false;
        }

        person.SetManager(managerId);
        await db.SaveChangesAsync(cancellationToken);
        LogManagerChanged(logger, personId, managerId);
        return true;
    }

    public async Task<IReadOnlyList<GroupDto>> ListGroupsAsync(CancellationToken cancellationToken)
    {
        var includeExternal = await CanManageGroupsAsync(cancellationToken);
        return await db.Groups.AsNoTracking()
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new GroupDto(g.Id, g.Key, g.Name, g.Description, includeExternal ? g.ExternalId : null))
            .ToListAsync(cancellationToken);
    }

    public async Task<PeopleResult<GroupDetailDto>> GetGroupAsync(Guid id, CancellationToken cancellationToken)
    {
        var includeExternal = await CanManageGroupsAsync(cancellationToken);
        var group = await db.Groups.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return PeopleError.NotFound("Group not found.");
        }

        var members = await db.Memberships.AsNoTracking()
            .Where(m => m.GroupId == id)
            .Join(db.Persons, m => m.PersonId, p => p.Id, (m, p) => new { p.Id, p.DisplayName, m.Source })
            .OrderBy(m => m.DisplayName).ThenBy(m => m.Id)
            .Select(m => new GroupMemberDto(m.Id, m.DisplayName, m.Source))
            .ToListAsync(cancellationToken);

        return new GroupDetailDto(group.Id, group.Key, group.Name, group.Description, includeExternal ? group.ExternalId : null, members);
    }

    public async Task<PeopleResult<GroupDto>> CreateGroupAsync(CreateGroupRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var key = request.Key?.Trim();
        if (key is null || !KeyPattern().IsMatch(key))
        {
            return PeopleError.Invalid("key", "Key must be 2-63 characters: lowercase letters, digits, '_' or '-', starting with a letter.");
        }

        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > Group.NameMaxLength)
        {
            return PeopleError.Invalid("name", $"Name is required and at most {Group.NameMaxLength} characters.");
        }

        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (description?.Length > Group.DescriptionMaxLength)
        {
            return PeopleError.Invalid("description", $"Description must be at most {Group.DescriptionMaxLength} characters.");
        }

        var externalId = string.IsNullOrWhiteSpace(request.ExternalId) ? null : request.ExternalId.Trim();
        if (externalId?.Length > Group.ExternalIdMaxLength)
        {
            return PeopleError.Invalid("externalId", $"External id must be at most {Group.ExternalIdMaxLength} characters.");
        }

        if (await db.Groups.AnyAsync(g => g.Key == key || (externalId != null && g.ExternalId == externalId), cancellationToken))
        {
            return PeopleError.Conflict("A group with that key or external id already exists.");
        }

        var now = timeProvider.GetUtcNow();
        var group = new Group(OrderedIds.Next(now), key, name, description, externalId, now);
        db.Groups.Add(group);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PersonProvisioner.IsUniqueViolation(ex))
        {
            return PeopleError.Conflict("A group with that key or external id already exists.");
        }

        LogGroupCreated(logger, group.Id, group.Key, externalId is not null);
        return new GroupDto(group.Id, group.Key, group.Name, group.Description, group.ExternalId);
    }

    public async Task<PeopleResult<bool>> AddMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken)
    {
        if (await RejectSelfChangeAsync(personId, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await RejectPrivilegedGroupAsync(groupId, personId, cancellationToken) is { } privileged)
        {
            return privileged;
        }

        if (!await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            return PeopleError.NotFound("Group not found.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, cancellationToken))
        {
            return PeopleError.NotFound("Person not found.");
        }

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.GroupId == groupId && m.PersonId == personId, cancellationToken);
        if (membership is null)
        {
            db.Memberships.Add(new GroupMembership(OrderedIds.Next(timeProvider.GetUtcNow()), groupId, personId, MembershipSource.Manual, timeProvider.GetUtcNow()));
        }
        else if (membership.Source != MembershipSource.Manual)
        {
            membership.MakeManual();
        }
        else
        {
            return false;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PersonProvisioner.IsUniqueViolation(ex))
        {
            return false;
        }

        LogMembershipChanged(logger, "Added", personId, groupId);
        return true;
    }

    public async Task<PeopleResult<bool>> RemoveMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken)
    {
        if (await RejectSelfChangeAsync(personId, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await RejectPrivilegedGroupAsync(groupId, personId, cancellationToken) is { } privileged)
        {
            return privileged;
        }

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.GroupId == groupId && m.PersonId == personId, cancellationToken);
        if (membership is null)
        {
            return PeopleError.NotFound("Membership not found.");
        }

        if (membership.Source == MembershipSource.IdentityProvider)
        {
            return PeopleError.Conflict("This membership comes from the identity provider. Remove the person from the IdP group instead.");
        }

        db.Memberships.Remove(membership);
        await db.SaveChangesAsync(cancellationToken);
        LogMembershipChanged(logger, "Removed", personId, groupId);
        return true;
    }

    private async Task<PersonDetailDto?> GetPersonDetailAsync(Guid id, bool includeEmail, CancellationToken cancellationToken)
    {
        var person = await db.Persons.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new { p.Id, p.DisplayName, p.Email, p.Kind, p.IsActive, p.ManagerFromDirectory, Manager = db.Persons.Where(m => m.Id == p.ManagerId).Select(m => new PersonSummaryDto(m.Id, m.DisplayName)).SingleOrDefault() })
            .SingleOrDefaultAsync(cancellationToken);
        if (person is null)
        {
            return null;
        }

        var groups = await db.Memberships.AsNoTracking()
            .Where(m => m.PersonId == id)
            .Join(db.Groups, m => m.GroupId, g => g.Id, (_, g) => g)
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new GroupSummaryDto(g.Id, g.Key, g.Name))
            .ToListAsync(cancellationToken);

        return new PersonDetailDto(person.Id, person.DisplayName, includeEmail ? person.Email : null, person.Kind, person.IsActive, groups, person.Manager, person.ManagerFromDirectory);
    }

    // Separation of duties: group membership grants record access, so nobody edits their own.
    private async Task<PeopleError?> RejectSelfChangeAsync(Guid personId, CancellationToken cancellationToken)
    {
        var me = await currentPerson.GetAsync(cancellationToken);
        if (me is null || me.Id == personId)
        {
            LogSelfChangeDenied(logger, personId);
            return PeopleError.Forbidden("You can't change your own group memberships.");
        }

        return null;
    }

    // Membership passes on the group's roles, so changing it in a group with a privileged role is assigning or revoking that role.
    private async Task<PeopleError?> RejectPrivilegedGroupAsync(Guid groupId, Guid personId, CancellationToken cancellationToken)
    {
        if ((await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.RolesAssignPrivileged)
            || !await privilegedGroups.HoldsPrivilegedRoleAsync(groupId, cancellationToken))
        {
            return null;
        }

        LogPrivilegedGroupDenied(logger, personId, groupId);
        return PeopleError.Forbidden("This group holds a privileged role, so changing its members requires roles.assign_privileged.");
    }

    private async Task<bool> CanSeeEmailAsync(CancellationToken cancellationToken) =>
        (await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.PeopleManage);

    private async Task<bool> CanManageGroupsAsync(CancellationToken cancellationToken) =>
        (await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.GroupsManage);

    [GeneratedRegex("^[a-z][a-z0-9_-]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 5100, Level = LogLevel.Information, Message = "Created group {GroupId} ({GroupKey}); IdP-linked: {Linked}")]
    private static partial void LogGroupCreated(ILogger logger, Guid groupId, string groupKey, bool linked);

    [LoggerMessage(EventId = 5101, Level = LogLevel.Information, Message = "{Change} person {PersonId} in group {GroupId}")]
    private static partial void LogMembershipChanged(ILogger logger, string change, Guid personId, Guid groupId);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Information, Message = "Manager of person {PersonId} set to {ManagerId}")]
    private static partial void LogManagerChanged(ILogger logger, Guid personId, Guid? managerId);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Warning, Message = "Denied a change of the manager of {PersonId}: the caller is that person or the manager named")]
    private static partial void LogManagerDenied(ILogger logger, Guid personId);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Warning, Message = "Denied change to own group membership by {PersonId}")]
    private static partial void LogSelfChangeDenied(ILogger logger, Guid personId);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Warning, Message = "Denied changing the membership of person {PersonId} in group {GroupId}: the group holds a privileged role")]
    private static partial void LogPrivilegedGroupDenied(ILogger logger, Guid personId, Guid groupId);
}
