using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Authorization;

namespace Noetrum.Modules.Access;

/// <summary>
/// Roles, permissions and (later) role assignments. Phase 0 exposes the built-in roles and the
/// caller's effective permissions; custom roles and database-backed assignments follow.
/// </summary>
public static class AccessModule
{
    public static IServiceCollection AddAccessModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddNoetrumAuthorization(configuration);

    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/me", MeEndpoints.GetMe)
            .WithName("GetMe")
            .WithTags("Access")
            .WithSummary("The caller's identity, roles and effective permissions (used by the UI to show or hide features).")
            .AllowAnyAuthenticatedUser();

        api.MapGet("/roles", RoleEndpoints.ListRoles)
            .WithName("ListRoles")
            .WithTags("Access")
            .WithSummary("Built-in and custom roles with their grants.")
            .RequirePermission(CorePermissions.RolesRead);

        api.MapGet("/permissions", RoleEndpoints.ListPermissions)
            .WithName("ListPermissions")
            .WithTags("Access")
            .WithSummary("Every permission published by every module.")
            .RequirePermission(CorePermissions.RolesRead);

        return api;
    }
}
