using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Data;

namespace Noetrum.Modules.Access.Application;

internal sealed class PrivilegedGroups(AccessDbContext db, RoleCatalog roles, TimeProvider timeProvider) : IPrivilegedGroups
{
    public async Task<bool> HoldsPrivilegedRoleAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var keys = await db.Assignments.AsNoTracking()
            .Where(a => a.GroupId == groupId && (a.ExpiresAt == null || a.ExpiresAt > now))
            .Select(a => a.RoleKey)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (keys.Count == 0)
        {
            return false;
        }

        // A role that no longer exists counts as privileged, as it does when its assignment is revoked: fail closed.
        var found = await roles.GetManyAsync(keys, cancellationToken);
        return found.Count < keys.Count || found.Any(r => r.IsPrivileged);
    }
}
