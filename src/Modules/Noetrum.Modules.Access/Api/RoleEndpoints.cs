using Microsoft.AspNetCore.Http;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Application;

namespace Noetrum.Modules.Access.Api;

internal static class RoleEndpoints
{
    public static async Task<IResult> ListRoles(RoleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRolesAsync(cancellationToken));

    public static async Task<IResult> GetRole(string key, RoleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetRoleAsync(key, cancellationToken));

    public static async Task<IResult> CreateRole(CreateRoleRequest request, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateRoleAsync(request, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.Created($"/api/v1/roles/{result.Value!.Key}", result.Value);
    }

    public static async Task<IResult> UpdateRole(string key, UpdateRoleRequest request, RoleService service, CancellationToken cancellationToken) =>
        ToResult(await service.UpdateRoleAsync(key, request, cancellationToken));

    public static async Task<IResult> DeleteRole(string key, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteRoleAsync(key, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.NoContent();
    }

    public static async Task<IResult> ListAssignments(
        string? roleKey, Guid? personId, Guid? groupId, bool? includeExpired, RoleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAssignmentsAsync(roleKey, personId, groupId, includeExpired ?? false, cancellationToken));

    public static async Task<IResult> Assign(AssignRoleRequest request, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.AssignAsync(request, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.Created($"/api/v1/role-assignments/{result.Value!.Id}", result.Value);
    }

    public static async Task<IResult> Revoke(Guid id, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.RevokeAsync(id, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.NoContent();
    }

    public static IEnumerable<PermissionDto> ListPermissions(PermissionCatalog catalog) =>
        catalog.All
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new PermissionDto(p.Name, p.Description, p.IsScoped, p.IsPrivileged));

    private static IResult ToResult<T>(AccessResult<T> result) => result.Error is { } error ? ToProblem(error) : TypedResults.Ok(result.Value);

    private static IResult ToProblem(AccessError error) => error.Kind switch
    {
        AccessErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
        AccessErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
        AccessErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
        _ => TypedResults.ValidationProblem(error.Errors),
    };
}
