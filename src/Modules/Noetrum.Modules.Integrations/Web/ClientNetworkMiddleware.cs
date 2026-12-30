using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Web;

/// <summary>
/// Service principals (client-credentials tokens and API keys) must belong to a registered, enabled integration
/// client and may only call from the networks allowed for it; otherwise they are rejected. Device agents are also
/// kept to the endpoints meant for them. People signing in
/// through the web app are unaffected. Runs right after authentication, before rate limiting, permissions and
/// idempotency, so a rejected call leaves no trace.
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

        if (reason is not null || clientId is null)
        {
            Log.ClientNetworkDenied(logger, clientId, address, reason ?? "the token has no client id claim");
            await TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Network not allowed",
                    detail: "This integration client isn't allowed to call the API from this network address. An Integration Admin can allow it.")
                .ExecuteAsync(context);
            return;
        }

        var client = await FindClientAsync(context, clientId);
        if (client is null)
        {
            Log.ClientNotRegistered(logger, clientId);
            await TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Integration client not registered",
                    detail: "This integration client isn't registered or is disabled. An Integration Admin can register it.")
                .ExecuteAsync(context);
            return;
        }

        // Checked here rather than per endpoint, so agents are kept out of a new endpoint until someone lets them in.
        if (AgentPrincipals.GetDevice(user) is { } device && context.GetEndpoint()?.Metadata.GetMetadata<AllowsAgentsMetadata>() is null)
        {
            Log.AgentEndpointDenied(logger, device, clientId, context.Request.Path);
            await TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Not for agents",
                    detail: "A device's key can only report that device and renew itself.")
                .ExecuteAsync(context);
            return;
        }

        context.Features.Set(new IntegrationClientFeature(client));
        await next(context);
    }

    private static async ValueTask<ServiceClient?> FindClientAsync(HttpContext context, string clientId)
    {
        foreach (var source in context.RequestServices.GetServices<IServiceClientSource>())
        {
            if (await source.FindAsync(clientId, context.RequestAborted) is { } client)
            {
                return client;
            }
        }

        return null;
    }
}

/// <summary>The calling integration client, once the network check has passed. Read by the rate limiter.</summary>
internal sealed record IntegrationClientFeature(ServiceClient Client);

