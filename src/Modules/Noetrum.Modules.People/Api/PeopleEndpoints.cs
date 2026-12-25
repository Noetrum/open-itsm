using Microsoft.AspNetCore.Http;
using Noetrum.Modules.People.Application;

namespace Noetrum.Modules.People.Api;

internal static class PeopleEndpoints
{
    public static async Task<IResult> Me(PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetMeAsync(cancellationToken));

    public static async Task<IResult> Search(string? search, int? limit, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.SearchAsync(search, limit, cancellationToken));

    public static async Task<IResult> GetPerson(Guid id, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetPersonAsync(id, cancellationToken));

    public static async Task<IResult> ListGroups(PeopleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListGroupsAsync(cancellationToken));

    public static async Task<IResult> GetGroup(Guid id, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetGroupAsync(id, cancellationToken));

    public static async Task<IResult> CreateGroup(CreateGroupRequest request, PeopleService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateGroupAsync(request, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.Created($"/api/v1/groups/{result.Value!.Id}", result.Value);
    }

    public static async Task<IResult> AddMember(Guid id, Guid personId, PeopleService service, CancellationToken cancellationToken)
    {
        var result = await service.AddMemberAsync(id, personId, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.NoContent();
    }

    public static async Task<IResult> RemoveMember(Guid id, Guid personId, PeopleService service, CancellationToken cancellationToken)
    {
        var result = await service.RemoveMemberAsync(id, personId, cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.NoContent();
    }

    private static IResult ToResult<T>(PeopleResult<T> result) => result.Error is { } error ? ToProblem(error) : TypedResults.Ok(result.Value);

    private static IResult ToProblem(PeopleError error) => error.Kind switch
    {
        PeopleErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
        PeopleErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
        PeopleErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
        _ => TypedResults.ValidationProblem(error.Errors),
    };
}
