using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Api;
using Noetrum.Modules.Access.Application;
using Noetrum.Modules.Access.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.Access;

/// <summary>
/// Roles and role assignments: built-in roles from code, custom roles and assignments to people and
/// groups from the database, merged into each caller's effective permissions.
/// </summary>
public static class AccessModule
{
    public static IServiceCollection AddAccessModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddNoetrumAuthorization(configuration);
        services.AddModuleDbContext<AccessDbContext>(configuration, AccessDbContext.SchemaName, migrationOrder: 30);
        services.TryAddScoped<RoleCatalog>();
        services.TryAddScoped<IRoleNames>(sp => sp.GetRequiredService<RoleCatalog>());
        services.TryAddScoped<IPrivilegedGroups, PrivilegedGroups>();
        services.TryAddScoped<IPersonPermissions, PersonPermissions>();
        services.TryAddScoped<RoleService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IRoleAssignmentSource, DatabaseRoleAssignmentSource>());
        return services;
    }

    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/me", MeEndpoints.GetMe)
            .WithName("GetMe")
            .WithTags("Access")
            .WithSummary("The caller's identity, roles and effective permissions (used by the UI to show or hide features).")
            .AllowAnyAuthenticatedUser();

        api.MapGet("/permissions", RoleEndpoints.ListPermissions)
            .WithName("ListPermissions")
            .WithTags("Access")
            .WithSummary("Every permission published by every module.")
            .RequirePermission(CorePermissions.RolesRead);

        var roles = api.MapGroup("/roles").WithTags("Access");

        roles.MapGet("/", RoleEndpoints.ListRoles)
            .WithName("ListRoles")
            .WithSummary("Built-in and custom roles with their grants.")
            .RequirePermission(CorePermissions.RolesRead);

        roles.MapGet("/{key}", RoleEndpoints.GetRole)
            .WithName("GetRole")
            .WithSummary("A role and its grants.")
            .RequirePermission(CorePermissions.RolesRead);

        roles.MapPost("/", RoleEndpoints.CreateRole)
            .WithName("CreateRole")
            .WithSummary("Create a custom role, from explicit grants or by cloning another role. Privileged grants need roles.assign_privileged.")
            .RequirePermission(CorePermissions.RolesManage);

        roles.MapPut("/{key}", RoleEndpoints.UpdateRole)
            .WithName("UpdateRole")
            .WithSummary("Replace a custom role's name, description and grants. Needs If-Match with the ETag from your last read. Built-in roles and roles you hold can't be changed.")
            .RequirePermission(CorePermissions.RolesManage);

        roles.MapDelete("/{key}", RoleEndpoints.DeleteRole)
            .WithName("DeleteRole")
            .WithSummary("Delete a custom role that has no assignments. Needs If-Match with the ETag from your last read.")
            .RequirePermission(CorePermissions.RolesManage);

        var assignments = api.MapGroup("/role-assignments").WithTags("Access");

        assignments.MapGet("/", RoleEndpoints.ListAssignments)
            .WithName("ListRoleAssignments")
            .WithSummary("Role assignments, filtered by role, person or group. Expired ones only with includeExpired.")
            .RequirePermission(CorePermissions.RolesRead);

        assignments.MapPost("/", RoleEndpoints.Assign)
            .WithName("AssignRole")
            .WithSummary("Assign a role to a person or group, optionally until a given time. Privileged roles need roles.assign_privileged and an expiry.")
            .RequirePermission(CorePermissions.RolesAssign);

        assignments.MapDelete("/{id:guid}", RoleEndpoints.Revoke)
            .WithName("RevokeRoleAssignment")
            .WithSummary("Revoke a role assignment.")
            .RequirePermission(CorePermissions.RolesAssign);

        return api;
    }
}
