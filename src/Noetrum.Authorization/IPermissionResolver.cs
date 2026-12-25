using System.Security.Claims;

namespace Noetrum.Authorization;

/// <summary>Computes the permissions a caller holds. Implementations must fail closed.</summary>
public interface IPermissionResolver
{
    ValueTask<EffectivePermissions> ResolveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
}
