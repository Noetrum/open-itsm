namespace Noetrum.Authorization;

/// <param name="Key">Stable identifier used in assignments and configuration, e.g. <c>agent</c>.</param>
/// <param name="IsPrivileged">
/// Privileged roles can only be assigned with <c>roles.assign_privileged</c>, cannot be granted
/// through IdP group mappings unless explicitly allowed, and every assignment is audited.
/// </param>
public sealed record RoleDefinition(
    string Key,
    string Name,
    string Description,
    bool IsPrivileged,
    bool IsBuiltIn,
    IReadOnlyList<PermissionGrant> Grants);
