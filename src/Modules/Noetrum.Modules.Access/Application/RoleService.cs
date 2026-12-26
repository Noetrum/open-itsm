using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.Access.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Access.Application;

/// <summary>
/// Custom roles and role assignments. Guardrails, on top of the endpoint permissions:
/// <list type="bullet">
/// <item>Built-in roles are immutable; clone them instead.</item>
/// <item>Anything touching a privileged role (one granting a privileged permission) needs <c>roles.assign_privileged</c>.</item>
/// <item>Privileged assignments must expire, so standing admin access is always a deliberate, dated decision.</item>
/// <item>Separation of duties: nobody assigns or revokes roles for themselves or a group they belong to, or edits a role they hold.</item>
/// <item>Only active people (not integrations) and existing groups can receive roles.</item>
/// </list>
/// </summary>
public sealed partial class RoleService(
    AccessDbContext db,
    RoleCatalog roles,
    PermissionCatalog permissions,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    TimeProvider timeProvider,
    ILogger<RoleService> logger)
{
    public const int MaxGrants = 200;

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken cancellationToken) =>
        [.. (await roles.AllAsync(cancellationToken)).Select(ToDto)];

    public async Task<AccessResult<VersionedRole>> GetRoleAsync(string key, CancellationToken cancellationToken)
    {
        if (BuiltInRoles.TryGet(key, out var builtIn))
        {
            return new VersionedRole(ToDto(builtIn), null);
        }

        var custom = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Key == key, cancellationToken);
        return custom is null ? AccessError.NotFound($"Role '{key}' not found.") : Versioned(custom);
    }

    public async Task<AccessResult<VersionedRole>> CreateRoleAsync(CreateRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var key = request.Key?.Trim();
        if (key is null || !KeyPattern().IsMatch(key))
        {
            return AccessError.Invalid("key", "Key must be 2-63 characters: lowercase letters, digits or '_', starting with a letter.");
        }

        if (BuiltInRoles.TryGet(key, out _) || await db.Roles.AnyAsync(r => r.Key == key, cancellationToken))
        {
            return AccessError.Conflict($"A role with key '{key}' already exists.");
        }

        IReadOnlyList<PermissionGrant> grants;
        if (request.Grants is not null)
        {
            var (parsed, error) = ParseGrants(request.Grants);
            if (error is not null)
            {
                return error;
            }

            grants = parsed!;
        }
        else if (!string.IsNullOrWhiteSpace(request.CloneFrom))
        {
            if (await roles.FindAsync(request.CloneFrom, cancellationToken) is not { } source)
            {
                return AccessError.Invalid("cloneFrom", $"Role '{request.CloneFrom}' not found.");
            }

            grants = source.Grants;
        }
        else
        {
            return AccessError.Invalid("grants", "Provide grants or a role to clone from.");
        }

        if (ValidateText(request.Name, request.Description) is { } textError)
        {
            return textError;
        }

        if (await PrivilegeCheckAsync(key, grants, cancellationToken) is { } privilegeError)
        {
            return privilegeError;
        }

        var privileged = permissions.IsPrivileged(grants);

        var now = timeProvider.GetUtcNow();
        var role = new CustomRole(OrderedIds.Next(now), key, request.Name!.Trim(), request.Description?.Trim() ?? string.Empty,
            CustomRole.ToJson(grants), privileged, now);
        db.Roles.Add(role);
        await db.SaveChangesAsync(cancellationToken);
        LogRoleChanged(logger, "Created", key, privileged);
        return Versioned(role);
    }

    /// <summary>Replaces a custom role. <paramref name="ifMatch"/> must carry the ETag from the caller's last read.</summary>
    public async Task<AccessResult<VersionedRole>> UpdateRoleAsync(string key, UpdateRoleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (role, loadError) = await LoadEditableRoleAsync(key, cancellationToken);
        if (loadError is not null)
        {
            return loadError;
        }

        if (request.Grants is null)
        {
            return AccessError.Invalid("grants", "Grants are required.");
        }

        var (grants, grantError) = ParseGrants(request.Grants);
        if (grantError is not null)
        {
            return grantError;
        }

        if (ValidateText(request.Name, request.Description) is { } textError)
        {
            return textError;
        }

        // Without this, roles.manage alone could turn an assigned role into a privileged one.
        if (await PrivilegeCheckAsync(key, grants!, cancellationToken) is { } privilegeError)
        {
            return privilegeError;
        }

        var privileged = permissions.IsPrivileged(grants!);
        if (privileged && !role!.IsPrivileged && await HasOpenEndedAssignmentsAsync(key, cancellationToken))
        {
            return AccessError.Conflict(
                $"Role '{key}' would become privileged, but it has assignments without an expiry. Revoke them and reassign with an expiry first.");
        }

        if (CheckIfMatch(role!, ifMatch) is { } preconditionError)
        {
            return preconditionError;
        }

        role!.Update(request.Name!.Trim(), request.Description?.Trim() ?? string.Empty, CustomRole.ToJson(grants!), privileged, timeProvider.GetUtcNow());
        if (!await TrySaveVersionedAsync(key, cancellationToken))
        {
            return AccessError.PreconditionFailed;
        }

        LogRoleChanged(logger, "Updated", key, privileged);
        return Versioned(role);
    }

    /// <summary>Deletes a custom role with no assignments. <paramref name="ifMatch"/> must carry the ETag from the caller's last read.</summary>
    public async Task<AccessResult<bool>> DeleteRoleAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (role, error) = await LoadEditableRoleAsync(key, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (await db.Assignments.AnyAsync(a => a.RoleKey == key, cancellationToken))
        {
            return AccessError.Conflict("The role still has assignments. Revoke them first.");
        }

        if (CheckIfMatch(role!, ifMatch) is { } preconditionError)
        {
            return preconditionError;
        }

        db.Roles.Remove(role!);
        if (!await TrySaveVersionedAsync(key, cancellationToken))
        {
            return AccessError.PreconditionFailed;
        }

        LogRoleChanged(logger, "Deleted", key, role!.IsPrivileged);
        return true;
    }

    public async Task<IReadOnlyList<RoleAssignmentDto>> ListAssignmentsAsync(string? roleKey, Guid? personId, Guid? groupId, bool includeExpired, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var query = db.Assignments.AsNoTracking();
        if (!string.IsNullOrEmpty(roleKey))
        {
            query = query.Where(a => a.RoleKey == roleKey);
        }

        if (personId is not null)
        {
            query = query.Where(a => a.PersonId == personId);
        }

        if (groupId is not null)
        {
            query = query.Where(a => a.GroupId == groupId);
        }

        if (!includeExpired)
        {
            query = query.Where(a => a.ExpiresAt == null || a.ExpiresAt > now);
        }

        var assignments = await query.OrderByDescending(a => a.Id).Take(500).ToListAsync(cancellationToken);
        return await ToDtosAsync(assignments, cancellationToken);
    }

    public async Task<AccessResult<RoleAssignmentDto>> AssignAsync(AssignRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await currentPerson.GetAsync(cancellationToken) is not { } me)
        {
            return AccessError.Forbidden("The caller has no person record.");
        }

        if ((request.PersonId is null) == (request.GroupId is null))
        {
            return AccessError.Invalid("personId", "Set exactly one of personId and groupId.");
        }

        if (string.IsNullOrWhiteSpace(request.RoleKey) || await roles.FindAsync(request.RoleKey, cancellationToken) is not { } role)
        {
            return AccessError.Invalid("roleKey", $"Role '{request.RoleKey}' not found.");
        }

        if (role.Key == BuiltInRoles.SelfService.Key)
        {
            return AccessError.Invalid("roleKey", "Every person already holds Self-Service.");
        }

        if (await GuardAsync(role, request.PersonId, request.GroupId, me, "assign", cancellationToken) is { } denied)
        {
            return denied;
        }

        var now = timeProvider.GetUtcNow();
        if (request.ExpiresAt is { } expires && expires <= now)
        {
            return AccessError.Invalid("expiresAt", "Expiry must be in the future.");
        }

        if (role.IsPrivileged && request.ExpiresAt is null)
        {
            return AccessError.Invalid("expiresAt", $"Role '{role.Key}' is privileged; its assignments must have an expiry.");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason?.Length > RoleAssignment.ReasonMaxLength)
        {
            return AccessError.Invalid("reason", $"Reason must be at most {RoleAssignment.ReasonMaxLength} characters.");
        }

        if (await ValidateTargetAsync(request.PersonId, request.GroupId, cancellationToken) is { } targetError)
        {
            return targetError;
        }

        var duplicate = await db.Assignments.AnyAsync(
            a => a.RoleKey == role.Key && a.PersonId == request.PersonId && a.GroupId == request.GroupId && (a.ExpiresAt == null || a.ExpiresAt > now),
            cancellationToken);
        if (duplicate)
        {
            return AccessError.Conflict("That role is already assigned there.");
        }

        var assignment = new RoleAssignment(OrderedIds.Next(now), role.Key, request.PersonId, request.GroupId, request.ExpiresAt, reason, me.Id, now);
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync(cancellationToken);

        var (targetKind, targetId) = request.PersonId is { } p ? ("person", p) : ("group", request.GroupId!.Value);
        if (role.IsPrivileged)
        {
            LogPrivilegedAssigned(logger, role.Key, targetKind, targetId, me.Id, request.ExpiresAt);
        }
        else
        {
            LogAssigned(logger, role.Key, targetKind, targetId, me.Id);
        }

        return (await ToDtosAsync([assignment], cancellationToken))[0];
    }

    public async Task<AccessResult<bool>> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await currentPerson.GetAsync(cancellationToken) is not { } me)
        {
            return AccessError.Forbidden("The caller has no person record.");
        }

        var assignment = await db.Assignments.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return AccessError.NotFound("Assignment not found.");
        }

        // A role deleted from code or the database is treated as privileged: fail closed.
        var role = await roles.FindAsync(assignment.RoleKey, cancellationToken)
            ?? new RoleDefinition(assignment.RoleKey, assignment.RoleKey, string.Empty, IsPrivileged: true, IsBuiltIn: false, []);

        if (await GuardAsync(role, assignment.PersonId, assignment.GroupId, me, "revoke", cancellationToken) is { } denied)
        {
            return denied;
        }

        db.Assignments.Remove(assignment);
        await db.SaveChangesAsync(cancellationToken);
        LogRevoked(logger, assignment.RoleKey, id, me.Id);
        return true;
    }

    private static AccessError? CheckIfMatch(CustomRole role, string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return AccessError.PreconditionRequired;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == role.Version ? null : AccessError.PreconditionFailed;
    }

    /// <summary>
    /// The role was loaded (tracked) with the version If-Match named, so the UPDATE/DELETE carries
    /// "WHERE xmin = &lt;that version&gt;": a write landing in between is caught by the database instead of
    /// being silently overwritten. False on such a conflict.
    /// </summary>
    private async Task<bool> TrySaveVersionedAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConcurrencyConflict(logger, key);
            return false;
        }
    }

    private VersionedRole Versioned(CustomRole role) => new(ToDto(roles.ToDefinition(role)), role.Version);

    private async Task<bool> HasOpenEndedAssignmentsAsync(string roleKey, CancellationToken cancellationToken) =>
        await db.Assignments.AnyAsync(a => a.RoleKey == roleKey && a.ExpiresAt == null, cancellationToken);

    private async Task<AccessError?> GuardAsync(RoleDefinition role, Guid? personId, Guid? groupId, CurrentPerson me, string action, CancellationToken cancellationToken)
    {
        if (role.IsPrivileged && !await HasAsync(CorePermissions.RolesAssignPrivileged, cancellationToken))
        {
            LogDenied(logger, $"{action}_privileged", role.Key);
            return AccessError.Forbidden($"Role '{role.Key}' is privileged and requires roles.assign_privileged.");
        }

        if (personId == me.Id || (groupId is { } g && me.GroupIds.Contains(g)))
        {
            LogDenied(logger, $"{action}_self", role.Key);
            return AccessError.Forbidden("You can't change role assignments for yourself or for a group you belong to.");
        }

        return null;
    }

    private async Task<(CustomRole? Role, AccessError? Error)> LoadEditableRoleAsync(string key, CancellationToken cancellationToken)
    {
        if (BuiltInRoles.TryGet(key, out _))
        {
            return (null, AccessError.Conflict("Built-in roles can't be changed. Clone the role instead."));
        }

        var role = await db.Roles.SingleOrDefaultAsync(r => r.Key == key, cancellationToken);
        if (role is null)
        {
            return (null, AccessError.NotFound($"Role '{key}' not found."));
        }

        var caller = await currentCaller.GetAsync(cancellationToken);
        if (caller.Permissions.RoleKeys.Contains(key, StringComparer.Ordinal))
        {
            LogDenied(logger, "edit_held_role", key);
            return (null, AccessError.Forbidden("You can't change a role you hold."));
        }

        // Editing an already privileged role; making a role privileged is checked against the new grants.
        if (role.IsPrivileged && !caller.Permissions.Has(CorePermissions.RolesAssignPrivileged))
        {
            LogDenied(logger, "edit_privileged_role", key);
            return (null, AccessError.Forbidden("Privileged roles require roles.assign_privileged."));
        }

        return (role, null);
    }

    private async Task<AccessError?> ValidateTargetAsync(Guid? personId, Guid? groupId, CancellationToken cancellationToken)
    {
        if (personId is { } p)
        {
            var people = await directory.GetPeopleAsync([p], cancellationToken);
            if (!people.TryGetValue(p, out var person) || !person.IsActive || person.Kind != PersonKind.Person)
            {
                return AccessError.Invalid("personId", "Roles can only be assigned to active people. Integrations get permissions from their credentials.");
            }
        }

        if (groupId is { } g && !(await directory.GetGroupsAsync([g], cancellationToken)).ContainsKey(g))
        {
            return AccessError.Invalid("groupId", "Group not found.");
        }

        return null;
    }

    private (IReadOnlyList<PermissionGrant>? Grants, AccessError? Error) ParseGrants(IReadOnlyList<GrantDto> dtos)
    {
        if (dtos.Count is 0 or > MaxGrants)
        {
            return (null, AccessError.Invalid("grants", $"Provide between 1 and {MaxGrants} grants."));
        }

        var grants = new List<PermissionGrant>();
        foreach (var dto in dtos)
        {
            if (dto?.Permission is null || !permissions.TryGet(dto.Permission, out var definition))
            {
                return (null, AccessError.Invalid("grants", $"Unknown permission '{dto?.Permission}'."));
            }

            var scope = PermissionScope.All;
            if (dto.Scope is not null && !GrantParser.TryParseScope(dto.Scope, out scope))
            {
                return (null, AccessError.Invalid("grants", $"Unknown scope '{dto.Scope}'. Use Own, Assigned, Group or All."));
            }

            if (!definition.IsScoped && scope != PermissionScope.All)
            {
                return (null, AccessError.Invalid("grants", $"'{dto.Permission}' isn't scoped; omit the scope or use All."));
            }

            grants.Add(new PermissionGrant(dto.Permission, scope));
        }

        return (grants.Distinct().ToList(), null);
    }

    private async Task<AccessError?> PrivilegeCheckAsync(string key, IReadOnlyList<PermissionGrant> grants, CancellationToken cancellationToken)
    {
        if (!permissions.IsPrivileged(grants) || await HasAsync(CorePermissions.RolesAssignPrivileged, cancellationToken))
        {
            return null;
        }

        LogDenied(logger, "grant_privileged_permissions", key);
        return AccessError.Forbidden("Roles with privileged permissions require roles.assign_privileged.");
    }

    private static AccessError? ValidateText(string? name, string? description)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > CustomRole.NameMaxLength)
        {
            return AccessError.Invalid("name", $"Name is required and at most {CustomRole.NameMaxLength} characters.");
        }

        return description?.Trim().Length > CustomRole.DescriptionMaxLength
            ? AccessError.Invalid("description", $"Description must be at most {CustomRole.DescriptionMaxLength} characters.")
            : null;
    }

    private async Task<bool> HasAsync(string permission, CancellationToken cancellationToken) =>
        (await currentCaller.GetAsync(cancellationToken)).Permissions.Has(permission);

    private async Task<IReadOnlyList<RoleAssignmentDto>> ToDtosAsync(IReadOnlyList<RoleAssignment> assignments, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var personIds = assignments.SelectMany(a => new[] { a.PersonId ?? Guid.Empty, a.AssignedById }).Where(id => id != Guid.Empty).ToHashSet();
        var groupIds = assignments.Where(a => a.GroupId is not null).Select(a => a.GroupId!.Value).ToHashSet();
        var people = await directory.GetPeopleAsync(personIds, cancellationToken);
        var groups = await directory.GetGroupsAsync(groupIds, cancellationToken);
        var roleDefinitions = (await roles.GetManyAsync([.. assignments.Select(a => a.RoleKey)], cancellationToken)).ToDictionary(r => r.Key, StringComparer.Ordinal);

        NamedRefDto Person(Guid id) => new(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person");

        return [.. assignments.Select(a =>
        {
            var role = roleDefinitions.GetValueOrDefault(a.RoleKey);
            return new RoleAssignmentDto(
                a.Id,
                a.RoleKey,
                role?.Name ?? a.RoleKey,
                role?.IsPrivileged ?? true,
                a.PersonId is { } p ? Person(p) : null,
                a.GroupId is { } g ? new NamedRefDto(g, groups.TryGetValue(g, out var info) ? info.Name : "Unknown group") : null,
                a.ExpiresAt,
                a.IsActiveAt(now),
                a.Reason,
                Person(a.AssignedById),
                a.CreatedAt);
        })];
    }

    internal static RoleDto ToDto(RoleDefinition r) => new(
        r.Key, r.Name, r.Description, r.IsPrivileged, r.IsBuiltIn,
        [.. r.Grants.Select(g => new GrantDto(g.Permission, g.Scope.ToString()))]);

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 6100, Level = LogLevel.Information, Message = "{Change} custom role {RoleKey} (privileged: {Privileged})")]
    private static partial void LogRoleChanged(ILogger logger, string change, string roleKey, bool privileged);

    [LoggerMessage(EventId = 6101, Level = LogLevel.Information, Message = "Assigned role {RoleKey} to {TargetKind} {TargetId} by {ActorId}")]
    private static partial void LogAssigned(ILogger logger, string roleKey, string targetKind, Guid targetId, Guid actorId);

    [LoggerMessage(EventId = 6102, Level = LogLevel.Warning, Message = "Privileged role {RoleKey} assigned to {TargetKind} {TargetId} by {ActorId}, expires {ExpiresAt}")]
    private static partial void LogPrivilegedAssigned(ILogger logger, string roleKey, string targetKind, Guid targetId, Guid actorId, DateTimeOffset? expiresAt);

    [LoggerMessage(EventId = 6103, Level = LogLevel.Information, Message = "Revoked role {RoleKey} assignment {AssignmentId} by {ActorId}")]
    private static partial void LogRevoked(ILogger logger, string roleKey, Guid assignmentId, Guid actorId);

    [LoggerMessage(EventId = 6105, Level = LogLevel.Information, Message = "Role {RoleKey} changed concurrently; rejected the stale write")]
    private static partial void LogConcurrencyConflict(ILogger logger, string roleKey);

    [LoggerMessage(EventId = 6104, Level = LogLevel.Warning, Message = "Denied {Action} for role {RoleKey}")]
    private static partial void LogDenied(ILogger logger, string action, string roleKey);
}
