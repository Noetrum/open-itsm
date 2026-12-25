using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Web;

/// <summary>
/// Service principals (client-credentials tokens) may only call from the networks allowed for their client
/// id; with none configured they are rejected. People signing in through the web app are unaffected.
/// Runs right after authentication, before permissions and idempotency, so a rejected call leaves no trace.
/// </summary>
internal sealed class ClientNetworkMiddleware(
    RequestDelegate next,
    AllowListCache cache,
    IOptionsMonitor<SecurityOptions> securityOptions,
    ILogger<ClientNetworkMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var user = context.User;
        var settings = securityOptions.CurrentValue;
        if (user.Identity?.IsAuthenticated != true || !ServicePrincipals.IsServicePrincipal(user, settings))
        {
            await next(context);
            return;
        }

        var clientId = ServicePrincipals.GetClientId(user, settings);
        var address = context.Connection.RemoteIpAddress;
        string? reason = null;
        if (clientId is null)
        {
            reason = "the token has no client id claim";
        }
        else if (address is null)
        {
            reason = "the caller's address is unknown";
        }
        else if (!(await cache.GetAsync(context.RequestAborted)).IsClientAllowed(clientId, address))
        {
            reason = "the address isn't in the client's allowed networks";
        }

        if (reason is null)
        {
            await next(context);
            return;
        }

        Log.ClientNetworkDenied(logger, clientId, address, reason);
        await TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Network not allowed",
                detail: "This integration client isn't allowed to call the API from this network address. An Integration Admin can allow it.")
            .ExecuteAsync(context);
    }
}
