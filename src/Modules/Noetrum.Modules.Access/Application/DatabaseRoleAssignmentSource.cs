using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.Access.Application;

/// <summary>Roles assigned in the database to the signed-in person or to any of their groups, excluding expired assignments.</summary>
internal sealed class DatabaseRoleAssignmentSource(
    AccessDbContext db,
    ICurrentPerson currentPerson,
    RoleCatalog roles,
    TimeProvider timeProvider) : IRoleAssignmentSource
{
    public async ValueTask<IReadOnlyList<RoleDefinition>> GetRolesAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken)
    {
        var person = await currentPerson.GetAsync(cancellationToken);
        if (person is null || person.Kind != PersonKind.Person)
        {
            return [];
        }

        var now = timeProvider.GetUtcNow();
        var groups = person.GroupIds.ToList();
        var keys = await db.Assignments.AsNoTracking()
            .Where(a => a.PersonId == person.Id || (a.GroupId != null && groups.Contains(a.GroupId.Value)))
            .Where(a => a.ExpiresAt == null || a.ExpiresAt > now)
            .Select(a => a.RoleKey)
            .Distinct()
            .ToListAsync(cancellationToken);

        return keys.Count == 0 ? [] : await roles.GetManyAsync(keys, cancellationToken);
    }
}
