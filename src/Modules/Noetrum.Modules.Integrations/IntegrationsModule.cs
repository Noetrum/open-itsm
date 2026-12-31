using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Integrations.Api;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Web;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Integrations;

/// <summary>
/// Integrations: registered clients (the only source of service principal permissions), API keys, rate
/// limits, and the allow lists for browser origins (CORS) and client networks. All deny by default.
/// </summary>
public static class IntegrationsModule
{
    public static IServiceCollection AddIntegrationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddNoetrumAuthorization(configuration);
        services.AddModuleDbContext<IntegrationsDbContext>(configuration, IntegrationsDbContext.SchemaName, migrationOrder: 40);
        services.AddOptions<IntegrationsOptions>()
            .BindConfiguration(IntegrationsOptions.SectionName)
            .Validate(o => o.IsValid(), "Integrations settings are out of range: AllowListRefreshInterval 1s-10m; Webhooks (poll interval, batch 1-200, attempts 1-50, delays, timeout up to 1 minute, CIDR networks); Events (source, retention at least 1 day, settle delay up to 1 minute); Agents (key lifetime 1-365 days, 1-1000000 devices per client).")
            .Validate(o => o.Webhooks.HasValidKeys(), "Integrations:Webhooks:SecretKey is required. It and any PreviousSecretKeys must each be 32 random bytes in base64, for example from 'openssl rand -base64 32'.")
            .Validate(
                o => o.RateLimits is { ClientPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute, AgentPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute, UserPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute, AnonymousPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute },
                "Integrations:RateLimits limits must be between 1 and 1000000 requests per minute.")
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.TryAddSingleton<AllowListCache>();
        services.TryAddScoped<IAllowListStore, DatabaseAllowListStore>();
        services.TryAddScoped<AllowListService>();
        services.TryAddScoped<IntegrationClientService>();
        services.TryAddScoped<AgentService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IServiceClientSource, DatabaseServiceClientSource>());

        services.TryAddSingleton(_ => JsonLogicEvaluator.CreateDefault());
        services.TryAddSingleton<WebhookSecretProtector>();
        services.TryAddSingleton<WebhookSecretEncryptionWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<WebhookSecretEncryptionWorker>());
        services.TryAddScoped<WebhookService>();
        services.TryAddScoped<IWebhookTargets, AutomationWebhookTargets>();
        services.TryAddScoped<EventFeedService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, EventLogOutboxHandler>());
        services.TryAddSingleton<WebhookDeliveryWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<WebhookDeliveryWorker>());
        services.AddHttpClient(WebhookDeliveryWorker.HttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan; // The worker applies Webhooks:Timeout per attempt.
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Noetrum-Webhooks/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler(sp =>
            {
                var integrationsOptions = sp.GetRequiredService<IOptionsMonitor<IntegrationsOptions>>();
                return new SocketsHttpHandler
                {
                    // Redirects and proxies would let a receiver steer the request past the address check.
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    UseCookies = false,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                    ConnectCallback = (context, cancellationToken) => WebhookDeliveryWorker.ConnectAsync(
                        context, WebhookTargets.ParseNetworks(integrationsOptions.CurrentValue.Webhooks.AllowedPrivateNetworks), cancellationToken),
                };
            });

        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthentication.SchemeName, configureOptions: null);
        services.AddRateLimiter(RateLimiting.Configure);

        services.AddCors();
        services.RemoveAll<ICorsPolicyProvider>();
        services.AddSingleton<ICorsPolicyProvider, AllowListCorsPolicyProvider>();
        return services;
    }

    /// <summary>CORS from the origin list. Call before authentication so preflight requests are answered.</summary>
    public static IApplicationBuilder UseIntegrationsCors(this IApplicationBuilder app) => app.UseCors();

    /// <summary>Network allow lists for service principals. Call right after authentication.</summary>
    public static IApplicationBuilder UseIntegrationNetworkRules(this IApplicationBuilder app) => app.UseMiddleware<ClientNetworkMiddleware>();

    /// <summary>Per-caller rate limits. Call after <see cref="UseIntegrationNetworkRules"/>, which identifies the client.</summary>
    public static IApplicationBuilder UseIntegrationRateLimits(this IApplicationBuilder app) => app.UseRateLimiter();

    public static IEndpointRouteBuilder MapIntegrationsEndpoints(this IEndpointRouteBuilder api)
    {
        var integrations = api.MapGroup("/integrations").WithTags("Integrations");
        var clients = integrations.MapGroup("/clients");

        clients.MapGet("/", IntegrationClientEndpoints.List)
            .WithName("ListIntegrationClients")
            .WithSummary("Registered integration clients. Only registered, enabled clients' tokens and API keys are accepted.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapPost("/", IntegrationClientEndpoints.Create)
            .WithName("CreateIntegrationClient")
            .WithSummary("Register an integration client by its OAuth client id (or a name, for API keys only). It starts with no permissions.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapGet("/{clientId}", IntegrationClientEndpoints.Get)
            .WithName("GetIntegrationClient")
            .WithSummary("An integration client with its ETag.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapPut("/{clientId}", IntegrationClientEndpoints.Update)
            .WithName("UpdateIntegrationClient")
            .WithSummary("Rename, enable or disable a client, or set its rate limit. Requires If-Match. Disabling stops its tokens and keys at once.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapDelete("/{clientId}", IntegrationClientEndpoints.Delete)
            .WithName("DeleteIntegrationClient")
            .WithSummary("Delete a client with its API keys, webhooks and allowed networks. Requires If-Match. Its audit history is kept.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        // Granting permissions is a role assignment, so it's for Security Admins, not Integration Admins.
        clients.MapGet("/{clientId}/permissions", IntegrationClientEndpoints.GetPermissions)
            .WithName("GetIntegrationClientPermissions")
            .WithSummary("The permissions granted to an integration client, with its ETag.")
            .RequirePermission(CorePermissions.RolesAssign);

        clients.MapPut("/{clientId}/permissions", IntegrationClientEndpoints.SetPermissions)
            .WithName("SetIntegrationClientPermissions")
            .WithSummary("Replace a client's permissions (held at scope All). Requires If-Match; privileged permissions also need roles.assign_privileged.")
            .RequirePermission(CorePermissions.RolesAssign);

        clients.MapGet("/{clientId}/api-keys", IntegrationClientEndpoints.ListKeys)
            .WithName("ListApiKeys")
            .WithSummary("A client's API keys (never their secrets).")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapPost("/{clientId}/api-keys", IntegrationClientEndpoints.CreateKey)
            .WithName("CreateApiKey")
            .WithSummary("Issue an API key, shown once. Keys expire within 365 days; send them as 'Authorization: Bearer nk_...'.")
            .RequirePermission(CorePermissions.IntegrationsManage)
            .ReturnsSecret();

        clients.MapDelete("/{clientId}/api-keys/{id:guid}", IntegrationClientEndpoints.RevokeKey)
            .WithName("RevokeApiKey")
            .WithSummary("Revoke an API key immediately. Revoked keys stay listed for the record.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapGet("/{clientId}/agents", AgentEndpoints.List)
            .WithName("ListEnrolledAgents")
            .WithSummary("The devices whose agents enrolled with a client, newest first, up to 200 a page. 'search' looks in names and external ids.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapPost("/{clientId}/agents/{id:guid}/block", AgentEndpoints.Block)
            .WithName("BlockEnrolledAgent")
            .WithSummary("Stop a device's key at once and keep it from enrolling again, for example when it was stolen. Releasing it undoes this.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapDelete("/{clientId}/agents/{id:guid}", AgentEndpoints.Release)
            .WithName("ReleaseEnrolledAgent")
            .WithSummary("Forget a device: its key stops at once and it can enrol again, for example after it was reinstalled. Its configuration item stays.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        var agents = api.MapGroup("/discovery/agents").WithTags("Discovery");

        agents.MapPost("/", AgentEndpoints.Enrol)
            .WithName("EnrolAgent")
            .WithSummary("Integrations only: enrol a device with a key that holds agents.enrol and nothing else. The answer holds the device's own key, shown once. "
                + "Until that key is used, enrolling again replaces it; after that the device is refused (409) unless its key expired or it was released.")
            .RequirePermission(CorePermissions.AgentsEnrol)
            .ReturnsSecret();

        agents.MapPost("/renew", AgentEndpoints.Renew)
            .WithName("RenewAgentKey")
            .WithSummary("Agents only: get the device's next key, shown once. The current key works until the next one is first used.")
            .RequirePermission(CorePermissions.CmdbDiscover)
            .AllowAgents()
            .ReturnsSecret();

        var webhooks = integrations.MapGroup("/webhooks");

        webhooks.MapGet("/", WebhookEndpoints.List)
            .WithName("ListWebhooks")
            .WithSummary("Webhooks, optionally for one client. Secrets are never returned after creation.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        webhooks.MapPost("/", WebhookEndpoints.Create)
            .WithName("CreateWebhook")
            .WithSummary("Send a client's chosen events to an HTTPS endpoint as signed CloudEvents. The signing secret is shown once. Nothing is sent unless the client holds events.read.")
            .RequirePermission(CorePermissions.IntegrationsManage)
            .ReturnsSecret();

        webhooks.MapGet("/{id:guid}", WebhookEndpoints.Get)
            .WithName("GetWebhook")
            .WithSummary("A webhook with its ETag.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        webhooks.MapPut("/{id:guid}", WebhookEndpoints.Update)
            .WithName("UpdateWebhook")
            .WithSummary("Change a webhook's URL, events or condition, or disable it. Requires If-Match.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        webhooks.MapDelete("/{id:guid}", WebhookEndpoints.Delete)
            .WithName("DeleteWebhook")
            .WithSummary("Delete a webhook and its delivery log. Requires If-Match.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        webhooks.MapPost("/{id:guid}/rotate-secret", WebhookEndpoints.RotateSecret)
            .WithName("RotateWebhookSecret")
            .WithSummary("Replace the signing secret, shown once. The old secret stops working at once. Requires If-Match.")
            .RequirePermission(CorePermissions.IntegrationsManage)
            .ReturnsSecret();

        webhooks.MapGet("/{id:guid}/deliveries", WebhookEndpoints.ListDeliveries)
            .WithName("ListWebhookDeliveries")
            .WithSummary("Recent deliveries, newest first, with status, attempts and the last error.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        webhooks.MapPost("/{id:guid}/deliveries/{deliveryId:guid}/redeliver", WebhookEndpoints.Redeliver)
            .WithName("RedeliverWebhook")
            .WithSummary("Send a delivery again from scratch, e.g. a dead-lettered one after the receiver was fixed. It keeps its webhook-id.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapGet("/allowed-origins", AllowListEndpoints.ListOrigins)
            .WithName("ListAllowedOrigins")
            .WithSummary("Websites allowed to call the API from a browser (CORS). Empty means none; the web app itself never needs an entry.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapPost("/allowed-origins", AllowListEndpoints.AddOrigin)
            .WithName("AddAllowedOrigin")
            .WithSummary("Allow a website (exact https origin, no wildcards) to call the API from a browser. Callers still need a token and permissions.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapDelete("/allowed-origins/{id:guid}", AllowListEndpoints.RemoveOrigin)
            .WithName("RemoveAllowedOrigin")
            .WithSummary("Stop allowing a website to call the API from a browser.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapGet("/allowed-networks", AllowListEndpoints.ListNetworks)
            .WithName("ListAllowedNetworks")
            .WithSummary("Address ranges integration clients may call from, optionally for one client. A client with none is rejected.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapPost("/allowed-networks", AllowListEndpoints.AddNetwork)
            .WithName("AddAllowedNetwork")
            .WithSummary("Allow an integration client to call from an IP address or CIDR range. An integration can't change its own list.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        integrations.MapDelete("/allowed-networks/{id:guid}", AllowListEndpoints.RemoveNetwork)
            .WithName("RemoveAllowedNetwork")
            .WithSummary("Remove an address range from an integration client's allowed networks.")
            .RequirePermission(CorePermissions.IntegrationsManage);

        api.MapGet("/events", WebhookEndpoints.ReadEvents)
            .WithTags("Events")
            .WithName("ReadEvents")
            .WithSummary("The event feed: CloudEvents in order, after a cursor (start from 0). Data holds ids, types, statuses and changed field names, never field values. Events are kept 30 days by default.")
            .RequirePermission(CorePermissions.EventsRead);

        return api;
    }
}
