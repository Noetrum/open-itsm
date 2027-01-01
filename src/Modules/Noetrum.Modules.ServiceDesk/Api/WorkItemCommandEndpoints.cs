using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.BulkRuns;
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

    public static async Task<Ok<IReadOnlyList<WorkItemCommandDto>>> ListMine(WorkItemCommandService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListMineAsync(cancellationToken));

    public static async Task<Ok<IReadOnlyList<RoleName>>> ListRoles(WorkItemCommandService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRolesAsync(cancellationToken));

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Run(
        Guid id, string key, RunWorkItemCommandRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, WorkItemCommandRunner runner, HttpResponse response,
        CancellationToken cancellationToken) =>
        Versioned(await runner.RunAsync(id, key, request, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<WorkItemCommandPreview>, ValidationProblem, ProblemHttpResult>> Preview(
        string key, PreviewWorkItemCommandRequest request, WorkItemCommandRunner runner, CancellationToken cancellationToken)
    {
        var result = await runner.PreviewAsync(key, request, cancellationToken);
        return result.Value is { } preview ? TypedResults.Ok(preview) : ToProblem<Ok<WorkItemCommandPreview>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<WorkItemCommandRunResult>, ValidationProblem, ProblemHttpResult>> RunOnMany(
        string key, RunWorkItemCommandOnManyRequest request, WorkItemCommandRunner runner, CancellationToken cancellationToken)
    {
        var result = await runner.RunOnManyAsync(key, request, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<WorkItemCommandRunResult>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<WorkItemCommandPreview>, ValidationProblem, ProblemHttpResult>> PreviewBulkUpdate(
        PreviewWorkItemBulkUpdateRequest request, WorkItemCommandRunner runner, CancellationToken cancellationToken)
    {
        var result = await runner.PreviewBulkUpdateAsync(request, cancellationToken);
        return result.Value is { } preview ? TypedResults.Ok(preview) : ToProblem<Ok<WorkItemCommandPreview>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<WorkItemCommandRunResult>, ValidationProblem, ProblemHttpResult>> BulkUpdate(
        WorkItemBulkUpdateRequest request, WorkItemCommandRunner runner, CancellationToken cancellationToken)
    {
        var result = await runner.BulkUpdateAsync(request, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<WorkItemCommandRunResult>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Ok<IReadOnlyList<BulkRunDto>>> ListRuns(WorkItemService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRunsAsync(cancellationToken));

    public static async Task<Results<Ok<WorkItemCommandRunResult>, ValidationProblem, ProblemHttpResult>> UndoRun(Guid runId, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.UndoRunAsync(runId, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<WorkItemCommandRunResult>>(result.Error ?? WorkItemError.NotFound);
    }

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
