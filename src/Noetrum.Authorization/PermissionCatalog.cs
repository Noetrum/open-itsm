using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Noetrum.Authorization;

/// <summary>All permissions published by all modules. Validated once at startup.</summary>
public sealed partial class PermissionCatalog
{
    private readonly FrozenDictionary<string, PermissionDefinition> _permissions;

    public PermissionCatalog(IEnumerable<IPermissionSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var permissions = new Dictionary<string, PermissionDefinition>(StringComparer.Ordinal);
        foreach (var permission in sources.SelectMany(s => s.GetPermissions()))
        {
            if (!NamePattern().IsMatch(permission.Name))
            {
                throw new InvalidOperationException($"Permission name '{permission.Name}' must match 'area.action' (lowercase letters and underscores).");
            }

            if (!permissions.TryAdd(permission.Name, permission))
            {
                throw new InvalidOperationException($"Permission '{permission.Name}' is published more than once.");
            }
        }

        _permissions = permissions.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public IEnumerable<PermissionDefinition> All => _permissions.Values;

    public bool TryGet(string name, out PermissionDefinition permission) => _permissions.TryGetValue(name, out permission!);

    /// <summary>Throws if <paramref name="role"/> grants an unknown permission or misuses scopes.</summary>
    public void Validate(RoleDefinition role)
    {
        ArgumentNullException.ThrowIfNull(role);

        foreach (var grant in role.Grants)
        {
            if (!TryGet(grant.Permission, out var permission))
            {
                throw new InvalidOperationException($"Role '{role.Key}' grants unknown permission '{grant.Permission}'.");
            }

            if (!permission.IsScoped && grant.Scope != PermissionScope.All)
            {
                throw new InvalidOperationException($"Role '{role.Key}' grants unscoped permission '{grant.Permission}' with scope {grant.Scope}.");
            }
        }
    }

    [GeneratedRegex("^[a-z]+(\\.[a-z_]+)+$")]
    private static partial Regex NamePattern();
}
