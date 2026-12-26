using System.Security.Claims;
using Noetrum.Authorization;

namespace Noetrum.Modules.Integrations.Application;

internal static class IntegrationCallers
{
    /// <summary>
    /// True when the caller is the integration client <paramref name="clientId"/>, or is a service principal
    /// whose client id can't be read (it can't prove it isn't). Integrations may not change their own setup.
    /// </summary>
    public static bool IsSelfOrUnidentified(ClaimsPrincipal? user, SecurityOptions settings, string clientId)
    {
        if (user is null || !ServicePrincipals.IsServicePrincipal(user, settings))
        {
            return false;
        }

        var callerClientId = ServicePrincipals.GetClientId(user, settings);
        return callerClientId is null
            || !AllowListRules.TryNormalizeClientId(callerClientId, out var caller, out _)
            || string.Equals(caller, clientId, StringComparison.Ordinal);
    }
}
