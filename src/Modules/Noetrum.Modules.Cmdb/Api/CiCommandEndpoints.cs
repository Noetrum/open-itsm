using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Persistence.BulkRuns;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.Cmdb.Api.CmdbEndpoints;

namespace Noetrum.Modules.Cmdb.Api;

internal static class CiCommandEndpoints
{
    public static async Task<Ok<IReadOnlyList<CiCommandDto>>> List(CiCommandService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<CiCommandDto>>, ValidationProblem, ProblemHttpResult>> ListMine(
        string? type, CiCommandService service, CancellationToken cancellationToken)
    {
        var result = await service.ListMineAsync(type, cancellationToken);
        return result.Value is { } commands ? TypedResults.Ok(commands) : ToProblem<Ok<IReadOnlyList<CiCommandDto>>>(result.Error);
    }

    public static async Task<Results<Ok<CiCommandDto>, ProblemHttpResult>> Get(string key, CiCommandService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } command)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Command '{key}' does not exist.");
        }

        response.Headers.ETag = EntityTag.Format(command.Version);
        return TypedResults.Ok(command.Command);
    }

    public static async Task<Results<Created<CiCommandDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateCiCommandRequest request, CiCommandService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } command)
        {
            return ToProblem<Created<CiCommandDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(command.Version);
        return TypedResults.Created($"/api/v1/cmdb/commands/{command.Command.Key}", command.Command);
    }

    public static async Task<Results<Ok<CiCommandDto>, ValidationProblem, ProblemHttpResult>> Update(
        string key, UpdateCiCommandRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CiCommandService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } command)
        {
            return ToProblem<Ok<CiCommandDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(command.Version);
        return TypedResults.Ok(command.Command);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, CiCommandService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(key, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    public static async Task<Results<Ok<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> Run(
        Guid id, string key, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.RunCommandAsync(id, key, ifMatch, cancellationToken);
        if (result.Value is not { } item)
        {
            return ToProblem<Ok<ConfigurationItemDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Results<Ok<CiCommandPreview>, ValidationProblem, ProblemHttpResult>> Preview(
        string key, PreviewCiCommandRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.PreviewCommandAsync(key, request, cancellationToken);
        return result.Value is { } preview ? TypedResults.Ok(preview) : ToProblem<Ok<CiCommandPreview>>(result.Error);
    }

    public static async Task<Results<Ok<CiCommandPreview>, ValidationProblem, ProblemHttpResult>> PreviewBulkUpdate(
        PreviewCiBulkUpdateRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.PreviewBulkUpdateAsync(request, cancellationToken);
        return result.Value is { } preview ? TypedResults.Ok(preview) : ToProblem<Ok<CiCommandPreview>>(result.Error);
    }

    public static async Task<Results<Ok<CiCommandRunResult>, ValidationProblem, ProblemHttpResult>> BulkUpdate(
        CiBulkUpdateRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.BulkUpdateAsync(request, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<CiCommandRunResult>>(result.Error);
    }

    public static async Task<Results<Ok<CiCommandRunResult>, ValidationProblem, ProblemHttpResult>> RunOnMany(
        string key, RunCiCommandRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.RunCommandOnManyAsync(key, request, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<CiCommandRunResult>>(result.Error);
    }

    public static async Task<Ok<IReadOnlyList<BulkRunDto>>> ListRuns(CmdbService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListRunsAsync(cancellationToken));

    public static async Task<Results<Ok<CiCommandRunResult>, ValidationProblem, ProblemHttpResult>> UndoRun(Guid runId, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.UndoRunAsync(runId, cancellationToken);
        return result.Value is { } run ? TypedResults.Ok(run) : ToProblem<Ok<CiCommandRunResult>>(result.Error);
    }
}
