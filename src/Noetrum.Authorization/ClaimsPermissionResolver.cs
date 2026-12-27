using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

/// <summary>
/// Resolves permissions. People get Self-Service, roles mapped from IdP groups in configuration,
/// the bootstrap admin role if configured, and roles from every <see cref="IRoleAssignmentSource"/>
/// (database-backed assignments). Service principals get the permissions granted to their registered
/// integration client (<see cref="IServiceClientSource"/>); an unregistered or disabled client gets none, and
/// neither does a deactivated person (<see cref="IAccountStatusSource"/>).
/// A token that names catalog permissions in its <c>roles</c>/<c>scope</c> claims narrows that grant to
/// the overlap, so a token can be down-scoped but never widened.
/// </summary>
internal sealed class ClaimsPermissionResolver(
    IOptionsMonitor<SecurityOptions> options,
    PermissionCatalog catalog,
    BootstrapAdminTracker bootstrapTracker,
    IEnumerable<IRoleAssignmentSource> assignmentSources,
    IEnumerable<IServiceClientSource> clientSources,
    IEnumerable<IAccountStatusSource> accountSources,
    ILogger<ClaimsPermissionResolver> logger) : IPermissionResolver
{
    private static readonly string[] ServicePermissionClaimTypes = ["roles", "scope", "scp"];

    public async ValueTask<EffectivePermissions> ResolveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var settings = options.CurrentValue;

        if (principal.Identity?.IsAuthenticated != true)
        {
            return EffectivePermissions.None;
        }

        var subject = principal.FindFirst(settings.SubjectClaimType)?.Value;

        if (ServicePrincipals.IsServicePrincipal(principal, settings))
        {
            return await ResolveServicePrincipalAsync(principal, settings, cancellationToken);
        }

        if (string.IsNullOrEmpty(subject))
        {
            Log.MissingSubject(logger, settings.SubjectClaimType);
            return EffectivePermissions.None;
        }

        foreach (var source in accountSources)
        {
            if (await source.IsDeactivatedAsync(principal, cancellationToken))
            {
                Log.PersonDeactivated(logger, subject);
                return EffectivePermissions.None;
            }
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
            if (bootstrapTracker.FirstUse(subject))
            {
                Log.BootstrapAdminUsed(logger, subject);
            }
        }

        foreach (var source in assignmentSources)
        {
            roles.AddRange(await source.GetRolesAsync(principal, subject, cancellationToken));
        }

        var effective = EffectivePermissions.FromRoles(roles.DistinctBy(r => r.Key, StringComparer.Ordinal));
        Log.Resolved(logger, subject, effective.RoleKeys);
        return effective;
    }

    private async ValueTask<EffectivePermissions> ResolveServicePrincipalAsync(ClaimsPrincipal principal, SecurityOptions settings, CancellationToken cancellationToken)
    {
        var clientId = ServicePrincipals.GetClientId(principal, settings);
        if (clientId is null)
        {
            Log.ServicePrincipalWithoutClientId(logger);
            return EffectivePermissions.None;
        }

        ServiceClient? client = null;
        foreach (var source in clientSources)
        {
            client = await source.FindAsync(clientId, cancellationToken);
            if (client is not null)
            {
                break;
            }
        }

        // No source (or no registration) fails closed: the IdP alone can't grant Noetrum permissions.
        if (client is null)
        {
            Log.ServiceClientNotRegistered(logger, clientId);
            return EffectivePermissions.None;
        }

        var granted = client.Permissions.Where(name => catalog.TryGet(name, out _)).Distinct(StringComparer.Ordinal).ToList();
        var requested = principal.Claims
            .Where(c => ServicePermissionClaimTypes.Contains(c.Type, StringComparer.Ordinal))
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(name => catalog.TryGet(name, out _))
            .ToHashSet(StringComparer.Ordinal);

        var narrowed = requested.Count > 0;
        if (narrowed)
        {
            granted = [.. granted.Where(requested.Contains)];
        }

        Log.ServicePrincipalResolved(logger, clientId, granted.Count, client.Permissions.Count, narrowed);
        return new EffectivePermissions([.. granted.Select(name => new PermissionGrant(name, PermissionScope.All))], []);
    }
}

/// <summary>Remembers which bootstrap admins have been logged so the warning appears once per subject per process.</summary>
internal sealed class BootstrapAdminTracker
{
    private readonly ConcurrentDictionary<string, bool> _seen = new(StringComparer.Ordinal);

    public bool FirstUse(string subject) => _seen.TryAdd(subject, true);
}
