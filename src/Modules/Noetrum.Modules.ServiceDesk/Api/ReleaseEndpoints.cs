using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class ReleaseEndpoints
{
    public static async Task<Ok<ReleaseList>> List(ReleaseService service, CancellationToken cancellationToken) => TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<ReleaseDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, ReleaseService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Ok<WorkItemReleaseDto>, ValidationProblem, ProblemHttpResult>> OfWorkItem(Guid id, ReleaseService service, CancellationToken cancellationToken) =>
        ToOk(await service.OfWorkItemAsync(id, cancellationToken));

    public static async Task<Results<Created<ReleaseDto>, ValidationProblem, ProblemHttpResult>> Create(SaveReleaseRequest request, ReleaseService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } release ? TypedResults.Created($"/api/v1/releases/{release.Id}", release) : ToProblem<Created<ReleaseDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<ReleaseDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveReleaseRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, ReleaseService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ReleaseService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.DeleteAsync(id, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> AddChange(Guid id, Guid changeId, ReleaseService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.AddChangeAsync(id, changeId, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveChange(Guid id, Guid changeId, ReleaseService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RemoveChangeAsync(id, changeId, cancellationToken));

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(WorkItemError? error) => error is null ? TypedResults.NoContent() : ToProblem<NoContent>(error);

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(WorkItemResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
