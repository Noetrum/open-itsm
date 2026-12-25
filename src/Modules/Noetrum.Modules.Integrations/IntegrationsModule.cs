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
/// Integration controls managed by Integration Admins at runtime: which websites may call the API from a
/// browser (CORS) and which networks each integration client may call from. Both deny by default.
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
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.TryAddSingleton<AllowListCache>();
        services.TryAddScoped<IAllowListStore, DatabaseAllowListStore>();
        services.TryAddScoped<AllowListService>();

        services.AddCors();
        services.RemoveAll<ICorsPolicyProvider>();
        services.AddSingleton<ICorsPolicyProvider, AllowListCorsPolicyProvider>();
        return services;
    }

    /// <summary>CORS from the origin list. Call before authentication so preflight requests are answered.</summary>
    public static IApplicationBuilder UseIntegrationsCors(this IApplicationBuilder app) => app.UseCors();

    /// <summary>Network allow lists for service principals. Call right after authentication.</summary>
    public static IApplicationBuilder UseIntegrationNetworkRules(this IApplicationBuilder app) => app.UseMiddleware<ClientNetworkMiddleware>();

    public static IEndpointRouteBuilder MapIntegrationsEndpoints(this IEndpointRouteBuilder api)
    {
        var integrations = api.MapGroup("/integrations").WithTags("Integrations");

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
