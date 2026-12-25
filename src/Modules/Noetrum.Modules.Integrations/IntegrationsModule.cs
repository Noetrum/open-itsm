using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Api;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Web;
using Noetrum.Persistence;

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
            .Validate(o => o.IsValid(), "Integrations:AllowListRefreshInterval must be between 1 second and 10 minutes.")
            .Validate(
                o => o.RateLimits is { ClientPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute, UserPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute, AnonymousPerMinute: >= 1 and <= RateLimitOptions.MaxPerMinute },
                "Integrations:RateLimits limits must be between 1 and 1000000 requests per minute.")
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.TryAddSingleton<AllowListCache>();
        services.TryAddScoped<IAllowListStore, DatabaseAllowListStore>();
        services.TryAddScoped<AllowListService>();
        services.TryAddScoped<IntegrationClientService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IServiceClientSource, DatabaseServiceClientSource>());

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
            .WithSummary("Delete a client with its API keys and allowed networks. Requires If-Match. Its audit history is kept.")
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
            .RequirePermission(CorePermissions.IntegrationsManage);

        clients.MapDelete("/{clientId}/api-keys/{id:guid}", IntegrationClientEndpoints.RevokeKey)
            .WithName("RevokeApiKey")
            .WithSummary("Revoke an API key immediately. Revoked keys stay listed for the record.")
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

        return api;
    }
}
