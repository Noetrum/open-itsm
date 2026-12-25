using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

public static class AuthorizationServiceCollectionExtensions
{
    /// <summary>
    /// Registers permission-based authorization with a deny-by-default fallback policy: any endpoint
    /// without <c>RequirePermission</c>, <c>AllowAnyAuthenticatedUser</c> or <c>AllowAnonymous</c> is rejected.
    /// </summary>
    public static IServiceCollection AddNoetrumAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SecurityOptions>()
            .Bind(configuration.GetSection(SecurityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SecurityOptions>, SecurityOptionsValidator>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionSource, CorePermissions>());
        services.TryAddSingleton(sp =>
        {
            var catalog = new PermissionCatalog(sp.GetServices<IPermissionSource>());
            foreach (var role in BuiltInRoles.All)
            {
                catalog.Validate(role);
            }

            return catalog;
        });

        services.AddHostedService<PermissionCatalogStartupCheck>();

        // Scoped: role assignment sources read the database per request.
        services.TryAddSingleton<BootstrapAdminTracker>();
        services.TryAddScoped<IPermissionResolver, ClaimsPermissionResolver>();
        services.TryAddScoped<RequestPermissions>();
        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentCaller, HttpCurrentCaller>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddAuthorization(options =>
        {
            // Authenticated callers hitting an endpoint with no declared authorization get 403;
            // anonymous callers get 401.
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireAssertion(_ => false)
                .Build();
        });

        return services;
    }
}
