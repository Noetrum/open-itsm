using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class QuickActionEndpoints
{
    public static async Task<Ok<IReadOnlyList<QuickActionDto>>> List(QuickActionService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<QuickActionDto>>, ProblemHttpResult>> ListForType(string typeKey, QuickActionService service, CancellationToken cancellationToken) =>
        await service.ListForTypeAsync(typeKey, cancellationToken) is { } actions
            ? TypedResults.Ok(actions)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Work item type '{typeKey}' does not exist.");

    public static async Task<Results<Ok<QuickActionDto>, ProblemHttpResult>> Get(string key, QuickActionService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } action)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Quick action '{key}' does not exist.");
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Ok(action.Action);
    }

    public static async Task<Results<Created<QuickActionDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateQuickActionRequest request, QuickActionService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } action)
        {
            return ToProblem<Created<QuickActionDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Created($"/api/v1/quick-actions/{action.Action.Key}", action.Action);
    }

    public static async Task<Results<Ok<QuickActionDto>, ValidationProblem, ProblemHttpResult>> Update(
        string key, UpdateQuickActionRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, QuickActionService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } action)
        {
            return ToProblem<Ok<QuickActionDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(action.Version);
        return TypedResults.Ok(action.Action);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, QuickActionService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(key, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
}
