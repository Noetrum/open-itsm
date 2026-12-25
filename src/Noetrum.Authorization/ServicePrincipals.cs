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

    /// <summary>The client id of a service principal token, or null when no configured claim carries one.</summary>
    public static string? GetClientId(ClaimsPrincipal principal, SecurityOptions options)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(options);

        return options.ClientIdClaimTypes
            .Select(type => principal.FindFirst(type)?.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    /// <summary>Trimmed, with GUID client ids (Entra) in their canonical lowercase form, as integration clients are registered.</summary>
    public static string NormalizeClientId(string clientId)
    {
        ArgumentNullException.ThrowIfNull(clientId);
        var trimmed = clientId.Trim();
        return Guid.TryParse(trimmed, out var guid) ? guid.ToString("D") : trimmed;
    }
}
