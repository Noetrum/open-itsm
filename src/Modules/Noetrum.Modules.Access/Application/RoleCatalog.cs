using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.Access.Domain;

namespace Noetrum.Modules.Access.Application;

/// <summary>Built-in roles from code plus custom roles from the database, as <see cref="RoleDefinition"/>s.</summary>
public sealed partial class RoleCatalog(AccessDbContext db, PermissionCatalog permissions, ILogger<RoleCatalog> logger) : IRoleNames
{
    async Task<IReadOnlyList<RoleName>> IRoleNames.ListAsync(CancellationToken cancellationToken) =>
        [.. (await AllAsync(cancellationToken)).Select(r => new RoleName(r.Key, r.Name))];

    public async Task<IReadOnlyList<RoleDefinition>> AllAsync(CancellationToken cancellationToken)
    {
        var custom = await db.Roles.AsNoTracking().OrderBy(r => r.Key).ToListAsync(cancellationToken);
        return [.. BuiltInRoles.All, .. custom.Select(ToDefinition)];
    }

    public async Task<RoleDefinition?> FindAsync(string key, CancellationToken cancellationToken)
    {
        if (BuiltInRoles.TryGet(key, out var builtIn))
        {
            return builtIn;
        }

        var custom = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Key == key, cancellationToken);
        return custom is null ? null : ToDefinition(custom);
    }

    public async Task<IReadOnlyList<RoleDefinition>> GetManyAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        var roles = new List<RoleDefinition>();
        var customKeys = new List<string>();
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            if (BuiltInRoles.TryGet(key, out var builtIn))
            {
                roles.Add(builtIn);
            }
            else
            {
                customKeys.Add(key);
            }
        }

        if (customKeys.Count > 0)
        {
            var custom = await db.Roles.AsNoTracking().Where(r => customKeys.Contains(r.Key)).ToListAsync(cancellationToken);
            roles.AddRange(custom.Select(ToDefinition));
        }

        return roles;
    }

    /// <summary>
    /// Stored grants are re-validated on every load: entries naming permissions that no longer exist,
    /// or invalid scopes, are dropped and logged. Privilege is recomputed so it can only go up.
    /// </summary>
    internal RoleDefinition ToDefinition(CustomRole role)
    {
        var grants = new List<PermissionGrant>();
        foreach (var (permission, node) in role.Grants)
        {
            if (!permissions.TryGet(permission, out var definition) || node is not JsonArray scopes)
            {
                LogDroppedGrant(logger, role.Key, permission);
                continue;
            }

            foreach (var scopeNode in scopes)
            {
                if (scopeNode is JsonValue value && value.GetValueKind() == JsonValueKind.String &&
                    GrantParser.TryParseScope(value.GetValue<string>(), out var scope) && (definition.IsScoped || scope == PermissionScope.All))
                {
                    grants.Add(new PermissionGrant(permission, scope));
                }
                else
                {
                    LogDroppedGrant(logger, role.Key, permission);
                }
            }
        }

        return new RoleDefinition(role.Key, role.Name, role.Description, role.IsPrivileged || permissions.IsPrivileged(grants), IsBuiltIn: false, grants);
    }

    [LoggerMessage(EventId = 6000, Level = LogLevel.Error, Message = "Custom role {RoleKey} has an invalid grant for {Permission}; ignoring it")]
    private static partial void LogDroppedGrant(ILogger logger, string roleKey, string permission);
}

internal static class GrantParser
{
    private static readonly Dictionary<string, PermissionScope> Scopes = new(StringComparer.Ordinal)
    {
        [nameof(PermissionScope.Own)] = PermissionScope.Own,
        [nameof(PermissionScope.Assigned)] = PermissionScope.Assigned,
        [nameof(PermissionScope.Group)] = PermissionScope.Group,
        [nameof(PermissionScope.All)] = PermissionScope.All,
    };

    /// <summary>Exact scope names only; numeric values and other spellings are rejected.</summary>
    public static bool TryParseScope(string? value, out PermissionScope scope) => Scopes.TryGetValue(value ?? string.Empty, out scope);
}
