using System.Security.Claims;

namespace Noetrum.Authorization;

/// <summary>
/// Supplies extra roles for a signed-in person, e.g. database-backed role assignments (Access module).
/// Not consulted for service principals, whose permissions come from their integration client. A source that
/// fails throws, so the request fails rather than running with partial permissions.
/// </summary>
public interface IRoleAssignmentSource
{
    ValueTask<IReadOnlyList<RoleDefinition>> GetRolesAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken);
}
