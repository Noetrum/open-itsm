using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.People.Domain;

namespace Noetrum.Modules.People.Api;

internal static class PeopleEndpoints
{
    public static async Task<Results<Ok<PersonDetailDto>, ValidationProblem, ProblemHttpResult>> Me(PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetMeAsync(cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<PersonDto>>, ValidationProblem, ProblemHttpResult>> Search(
        string? search, int? limit, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.SearchAsync(search, limit, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<PersonNameDto>>, ValidationProblem, ProblemHttpResult>> GetNames(
        Guid[] id, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetNamesAsync(id, cancellationToken));

    public static async Task<Results<Ok<PersonDetailDto>, ValidationProblem, ProblemHttpResult>> GetPerson(Guid id, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetPersonAsync(id, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> SetManager(
        Guid id, SetManagerRequest request, PeopleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.SetManagerAsync(id, request.ManagerId, cancellationToken));

    public static async Task<Results<Ok<DirectoryPeoplePage>, ValidationProblem, ProblemHttpResult>> ListDirectoryPeople(
        Guid? after, int? limit, DirectorySyncService service, CancellationToken cancellationToken) =>
        ToResult(await service.ListAsync(after, limit, cancellationToken));

    public static async Task<Results<Ok<DirectorySyncResponse>, ValidationProblem, ProblemHttpResult>> SyncDirectoryPeople(
        DirectorySyncRequest request, DirectorySyncService service, CancellationToken cancellationToken) =>
        ToResult(await service.SyncAsync(request, cancellationToken));

    public static async Task<Results<Ok<DirectoryMembersResponse>, ValidationProblem, ProblemHttpResult>> SyncDirectoryMembers(
        Guid id, DirectoryMembersRequest request, DirectorySyncService service, CancellationToken cancellationToken) =>
        ToResult(await service.SyncMembersAsync(id, request, cancellationToken));

    public static async Task<Ok<IReadOnlyList<GroupDto>>> ListGroups(PeopleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListGroupsAsync(cancellationToken));

    public static async Task<Results<Ok<GroupDetailDto>, ValidationProblem, ProblemHttpResult>> GetGroup(Guid id, PeopleService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetGroupAsync(id, cancellationToken));

    public static async Task<Results<Created<GroupDto>, ValidationProblem, ProblemHttpResult>> CreateGroup(
        CreateGroupRequest request, PeopleService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateGroupAsync(request, cancellationToken);
        return result.Error is { } error ? ToProblem<Created<GroupDto>>(error) : TypedResults.Created($"/api/v1/groups/{result.Value!.Id}", result.Value);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> AddMember(Guid id, Guid personId, PeopleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.AddMemberAsync(id, personId, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveMember(Guid id, Guid personId, PeopleService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RemoveMemberAsync(id, personId, cancellationToken));

    public static async Task<Ok<MyListColumnsDto>> GetListColumns(ListColumnService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetAsync(cancellationToken));

    public static async Task<Results<Ok<MyListColumnsDto>, ValidationProblem, ProblemHttpResult>> ChooseListColumns(
        ListKind list, ChooseListColumnsRequest request, ListColumnService service, CancellationToken cancellationToken) =>
        ToResult(await service.ChooseAsync(list, request, cancellationToken));

    public static async Task<Results<Ok<ListColumnsDto>, ValidationProblem, ProblemHttpResult>> ChooseDefaultListColumns(
        ListKind list, ChooseListColumnsRequest request, ListColumnService service, CancellationToken cancellationToken) =>
        ToResult(await service.ChooseDefaultAsync(list, request, cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToResult<T>(PeopleResult<T> result) =>
        result.Error is { } error ? ToProblem<Ok<T>>(error) : TypedResults.Ok(result.Value);

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(PeopleResult<bool> result) =>
        result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(PeopleError error)
        where TSuccess : IResult => error.Kind switch
        {
            PeopleErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            PeopleErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            PeopleErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
