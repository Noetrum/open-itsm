using Noetrum.Authorization;

namespace Noetrum.Modules.Access;

internal static class RoleEndpoints
{
    public static IEnumerable<RoleDto> ListRoles() =>
        BuiltInRoles.All.Select(r => new RoleDto(
            r.Key,
            r.Name,
            r.Description,
            r.IsPrivileged,
            r.IsBuiltIn,
            [.. r.Grants.Select(g => new GrantDto(g.Permission, g.Scope.ToString()))]));

    public static IEnumerable<PermissionDto> ListPermissions(PermissionCatalog catalog) =>
        catalog.All
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new PermissionDto(p.Name, p.Description, p.IsScoped));
}
