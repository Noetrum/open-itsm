using System.Security.Claims;

namespace Noetrum.Authorization;

/// <summary>Scoped (per request) cache so permissions are resolved at most once per request.</summary>
public sealed class RequestPermissions(IPermissionResolver resolver)
{
    private ClaimsPrincipal? _principal;
    private EffectivePermissions? _permissions;

    public async ValueTask<EffectivePermissions> GetAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (_permissions is not null && ReferenceEquals(principal, _principal))
        {
            return _permissions;
        }

        var permissions = await resolver.ResolveAsync(principal, cancellationToken);
        (_principal, _permissions) = (principal, permissions);
        return permissions;
    }
}
