namespace Noetrum.Authorization;

/// <summary>
/// The roles a person has without any assignment in the database: Self-Service, roles mapped from their identity
/// provider groups, and the bootstrap admin role.
/// </summary>
public static class ConfiguredRoles
{
    /// <param name="groups">Values of the person's group claims.</param>
    public static IReadOnlyList<RoleDefinition> For(SecurityOptions settings, string subject, IEnumerable<string> groups)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(groups);

        var roles = new List<RoleDefinition> { BuiltInRoles.SelfService };
        foreach (var group in groups)
        {
            if (!settings.GroupRoleMappings.TryGetValue(group, out var roleKeys))
            {
                continue;
            }

            foreach (var key in roleKeys)
            {
                // Options are validated at startup; re-check here so a bad reload fails closed.
                if (BuiltInRoles.TryGet(key, out var role) && (!role.IsPrivileged || settings.AllowPrivilegedGroupMappings))
                {
                    roles.Add(role);
                }
            }
        }

        if (IsBootstrapAdmin(settings, subject))
        {
            roles.Add(BuiltInRoles.SystemAdministrator);
        }

        return roles;
    }

    internal static bool IsBootstrapAdmin(SecurityOptions settings, string subject) => settings.BootstrapAdmins.Contains(subject, StringComparer.Ordinal);
}
