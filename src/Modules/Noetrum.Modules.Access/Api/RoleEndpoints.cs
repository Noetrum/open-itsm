using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Application;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Access.Api;

internal static class RoleEndpoints
{
    public static async Task<Ok<IReadOnlyList<RoleDto>>> ListRoles(RoleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRolesAsync(cancellationToken));

    public static async Task<Results<Ok<RoleDto>, ValidationProblem, ProblemHttpResult>> GetRole(
        string key, RoleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.GetRoleAsync(key, cancellationToken), response);

    public static async Task<Results<Created<RoleDto>, ValidationProblem, ProblemHttpResult>> CreateRole(
        CreateRoleRequest request, RoleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateRoleAsync(request, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Created<RoleDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Created($"/api/v1/roles/{result.Value.Role.Key}", result.Value.Role);
    }

    public static async Task<Results<Ok<RoleDto>, ValidationProblem, ProblemHttpResult>> UpdateRole(
        string key,
        UpdateRoleRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        RoleService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        Versioned(await service.UpdateRoleAsync(key, request, ifMatch, cancellationToken), response);

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteRole(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, RoleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.DeleteRoleAsync(key, ifMatch, cancellationToken));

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

    private static Results<Ok<RoleDto>, ValidationProblem, ProblemHttpResult> Versioned(AccessResult<VersionedRole> result, HttpResponse response)
    {
        if (result.Error is { } error)
        {
            return ToProblem<Ok<RoleDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.Role);
    }

    private static void SetETag(HttpResponse response, ulong? version)
    {
        if (version is { } v)
        {
            response.Headers.ETag = EntityTag.Format(v);
        }
    }

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(AccessResult<bool> result) =>
        result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(AccessError error)
        where TSuccess : IResult => error.Kind switch
        {
            AccessErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            AccessErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            AccessErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            AccessErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Detail),
            AccessErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Detail),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
