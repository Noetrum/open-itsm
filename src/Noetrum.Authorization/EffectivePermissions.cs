using System.Collections.Frozen;

namespace Noetrum.Authorization;

/// <summary>The union of every grant a caller holds, resolved once per request.</summary>
public sealed class EffectivePermissions
{
    private readonly FrozenDictionary<string, FrozenSet<PermissionScope>> _grants;

    public EffectivePermissions(IEnumerable<PermissionGrant> grants, IEnumerable<string> roleKeys)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(roleKeys);

        _grants = grants
            .GroupBy(g => g.Permission, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => x.Scope).ToFrozenSet(), StringComparer.Ordinal);
        RoleKeys = [.. roleKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    public static EffectivePermissions None { get; } = new([], []);

    public IReadOnlyList<string> RoleKeys { get; }

    public IEnumerable<string> Permissions => _grants.Keys;

    public bool Has(string permission) => _grants.ContainsKey(permission);

    public bool Has(string permission, PermissionScope scope) =>
        _grants.TryGetValue(permission, out var scopes) && (scopes.Contains(scope) || scopes.Contains(PermissionScope.All));

    /// <summary>Scopes held for <paramref name="permission"/>; used to build row-level query filters.</summary>
    public IReadOnlySet<PermissionScope> ScopesFor(string permission) =>
        _grants.TryGetValue(permission, out var scopes) ? scopes : FrozenSet<PermissionScope>.Empty;

    public static EffectivePermissions FromRoles(IEnumerable<RoleDefinition> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var list = roles.ToList();
        return new(list.SelectMany(r => r.Grants), list.Select(r => r.Key));
    }
}
