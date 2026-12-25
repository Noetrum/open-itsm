using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

/// <summary>
/// Resolves permissions from token claims and configuration. People get Self-Service plus any
/// mapped IdP-group roles; service principals get only the permissions explicitly named in their
/// <c>roles</c>/<c>scope</c> claims. The Access module will replace the configuration-based role
/// mappings with database-backed assignments.
/// </summary>
internal sealed class ClaimsPermissionResolver(
    IOptionsMonitor<SecurityOptions> options,
    PermissionCatalog catalog,
    ILogger<ClaimsPermissionResolver> logger) : IPermissionResolver
{
    private static readonly string[] ServicePermissionClaimTypes = ["roles", "scope", "scp"];

    private readonly ConcurrentDictionary<string, bool> _bootstrapLogged = new(StringComparer.Ordinal);

    public ValueTask<EffectivePermissions> ResolveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var settings = options.CurrentValue;

        if (principal.Identity?.IsAuthenticated != true)
        {
            return ValueTask.FromResult(EffectivePermissions.None);
        }

        var subject = principal.FindFirst(settings.SubjectClaimType)?.Value;

        if (IsServicePrincipal(principal, settings))
        {
            return ValueTask.FromResult(ResolveServicePrincipal(principal, subject));
        }

        if (string.IsNullOrEmpty(subject))
        {
            Log.MissingSubject(logger, settings.SubjectClaimType);
            return ValueTask.FromResult(EffectivePermissions.None);
        }

        var roles = new List<RoleDefinition> { BuiltInRoles.SelfService };

        foreach (var group in principal.FindAll(settings.GroupClaimType).Select(c => c.Value))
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

        if (settings.BootstrapAdmins.Contains(subject, StringComparer.Ordinal))
        {
            roles.Add(BuiltInRoles.SystemAdministrator);
            if (_bootstrapLogged.TryAdd(subject, true))
            {
                Log.BootstrapAdminUsed(logger, subject);
            }
        }

        var effective = EffectivePermissions.FromRoles(roles.Distinct());
        Log.Resolved(logger, subject, effective.RoleKeys);
        return ValueTask.FromResult(effective);
    }

    private EffectivePermissions ResolveServicePrincipal(ClaimsPrincipal principal, string? subject)
    {
        var requested = principal.Claims
            .Where(c => ServicePermissionClaimTypes.Contains(c.Type, StringComparer.Ordinal))
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var granted = requested
            .Where(name => catalog.TryGet(name, out _))
            .Select(name => new PermissionGrant(name, PermissionScope.All))
            .ToList();

        Log.ServicePrincipalResolved(logger, subject ?? "(none)", granted.Count, requested.Count - granted.Count);
        return new EffectivePermissions(granted, []);
    }

    private static bool IsServicePrincipal(ClaimsPrincipal principal, SecurityOptions settings) =>
        principal.HasClaim("idtyp", "app")
        || settings.ServicePrincipalClaims.Any(m => principal.HasClaim(m.Type, m.Value));
}
