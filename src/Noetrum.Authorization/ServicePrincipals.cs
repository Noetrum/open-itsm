using System.Security.Claims;

namespace Noetrum.Authorization;

public static class ServicePrincipals
{
    /// <summary>True for client-credentials tokens: Entra app-only tokens (<c>idtyp=app</c>) or a configured claim match.</summary>
    public static bool IsServicePrincipal(ClaimsPrincipal principal, SecurityOptions options)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(options);

        return principal.HasClaim("idtyp", "app")
            || options.ServicePrincipalClaims.Any(m => principal.HasClaim(m.Type, m.Value));
    }
}
