using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class WorkItemCommandEndpoints
{
    public static async Task<Ok<IReadOnlyList<WorkItemCommandDto>>> List(WorkItemCommandService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<WorkItemCommandDto>>, ProblemHttpResult>> ListForType(string typeKey, WorkItemCommandService service, CancellationToken cancellationToken) =>
        await service.ListForTypeAsync(typeKey, cancellationToken) is { } actions
            ? TypedResults.Ok(actions)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Work item type '{typeKey}' does not exist.");

    public static async Task<Results<Ok<WorkItemCommandDto>, ProblemHttpResult>> Get(string key, WorkItemCommandService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } action)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Command '{key}' does not exist.");
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Ok(action.Action);
    }

    public static async Task<Results<Created<WorkItemCommandDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateWorkItemCommandRequest request, WorkItemCommandService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } action)
        {
            return ToProblem<Created<WorkItemCommandDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Created($"/api/v1/commands/{action.Action.Key}", action.Action);
    }

    public static async Task<Results<Ok<WorkItemCommandDto>, ValidationProblem, ProblemHttpResult>> Update(
        string key, UpdateWorkItemCommandRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, WorkItemCommandService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } action)
        {
            return ToProblem<Ok<WorkItemCommandDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Ok(action.Action);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, WorkItemCommandService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(key, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
}
