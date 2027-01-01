using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class TeamAssignmentEndpoints
{
    public static async Task<Ok<IReadOnlyList<TeamAssignmentDto>>> List(TeamAssignmentService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<TeamAssignmentDto>, ValidationProblem, ProblemHttpResult>> Set(
        Guid groupId, SetTeamAssignmentRequest request, TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.SetAsync(groupId, request, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<TeamMemberDto>>, ValidationProblem, ProblemHttpResult>> ListMembers(
        Guid groupId, TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.ListMembersAsync(groupId, cancellationToken));

    public static async Task<Results<Ok<AssignmentPauseDto>, ValidationProblem, ProblemHttpResult>> Pause(
        Guid personId, PauseAssignmentRequest request, TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.PauseAsync(personId, request, cancellationToken));

    public static async Task<Results<Ok<AssignmentPauseDto>, ValidationProblem, ProblemHttpResult>> Resume(
        Guid personId, TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.ResumeAsync(personId, cancellationToken));

    public static async Task<Ok<AssignmentPauseDto>> GetMine(TeamAssignmentService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetMyPauseAsync(cancellationToken));

    public static async Task<Results<Ok<AssignmentPauseDto>, ValidationProblem, ProblemHttpResult>> PauseMine(
        PauseAssignmentRequest request, TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.PauseMineAsync(request, cancellationToken));

    public static async Task<Results<Ok<AssignmentPauseDto>, ValidationProblem, ProblemHttpResult>> ResumeMine(
        TeamAssignmentService service, CancellationToken cancellationToken) =>
        ToResult(await service.ResumeMineAsync(cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToResult<T>(WorkItemResult<T> result)
        where T : class =>
        result.Value is { } value ? TypedResults.Ok(value) : WorkItemEndpoints.ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
