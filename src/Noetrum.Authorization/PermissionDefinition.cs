namespace Noetrum.Authorization;

/// <summary>
/// Which records a scoped permission applies to. A grant carries exactly one scope; holding
/// several grants for the same permission unions their scopes.
/// </summary>
public enum PermissionScope
{
    /// <summary>Records where the caller is the requester or creator.</summary>
    Own = 0,

    /// <summary>Records assigned to the caller.</summary>
    Assigned = 1,

    /// <summary>Records assigned to one of the caller's groups.</summary>
    Group = 2,

    /// <summary>Every record.</summary>
    All = 3,
}

/// <summary>A code-defined capability, named <c>area.action</c> (e.g. <c>workitems.read</c>).</summary>
/// <param name="IsScoped">
/// <c>true</c> when the permission applies to records and must be granted with a <see cref="PermissionScope"/>.
/// Unscoped permissions (e.g. <c>metadata.manage</c>) are always granted at <see cref="PermissionScope.All"/>.
/// </param>
/// <param name="IsPrivileged">
/// <c>true</c> for permissions that can grant access or mint credentials (managing roles, groups,
/// integrations, the system). Any role containing one is privileged.
/// </param>
public sealed record PermissionDefinition(string Name, string Description, bool IsScoped, bool IsPrivileged = false);

public sealed record PermissionGrant(string Permission, PermissionScope Scope = PermissionScope.All);
