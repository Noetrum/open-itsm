using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Application;

namespace Noetrum.Modules.Access.Api;

internal static class RoleEndpoints
{
    public static async Task<Ok<IReadOnlyList<RoleDto>>> ListRoles(RoleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRolesAsync(cancellationToken));

    public static async Task<Results<Ok<RoleDto>, ValidationProblem, ProblemHttpResult>> GetRole(string key, RoleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetRoleAsync(key, cancellationToken));

    public static async Task<Results<Created<RoleDto>, ValidationProblem, ProblemHttpResult>> CreateRole(
        CreateRoleRequest request, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateRoleAsync(request, cancellationToken);
        return result.Error is { } error ? ToProblem<Created<RoleDto>>(error) : TypedResults.Created($"/api/v1/roles/{result.Value!.Key}", result.Value);
    }

    public static async Task<Results<Ok<RoleDto>, ValidationProblem, ProblemHttpResult>> UpdateRole(
        string key, UpdateRoleRequest request, RoleService service, CancellationToken cancellationToken) =>
        ToResult(await service.UpdateRoleAsync(key, request, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteRole(string key, RoleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.DeleteRoleAsync(key, cancellationToken));

    public static async Task<Ok<IReadOnlyList<RoleAssignmentDto>>> ListAssignments(
        string? roleKey, Guid? personId, Guid? groupId, bool? includeExpired, RoleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAssignmentsAsync(roleKey, personId, groupId, includeExpired ?? false, cancellationToken));

    public static async Task<Results<Created<RoleAssignmentDto>, ValidationProblem, ProblemHttpResult>> Assign(
        AssignRoleRequest request, RoleService service, CancellationToken cancellationToken)
    {
        var result = await service.AssignAsync(request, cancellationToken);
        return result.Error is { } error
            ? ToProblem<Created<RoleAssignmentDto>>(error)
            : TypedResults.Created($"/api/v1/role-assignments/{result.Value!.Id}", result.Value);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Revoke(Guid id, RoleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RevokeAsync(id, cancellationToken));

    public static IEnumerable<PermissionDto> ListPermissions(PermissionCatalog catalog) =>
        catalog.All
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new PermissionDto(p.Name, p.Description, p.IsScoped, p.IsPrivileged));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToResult<T>(AccessResult<T> result) =>
        result.Error is { } error ? ToProblem<Ok<T>>(error) : TypedResults.Ok(result.Value);

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(AccessResult<bool> result) =>
        result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(AccessError error)
        where TSuccess : IResult => error.Kind switch
        {
            AccessErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            AccessErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            AccessErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
