using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class TypeItemEndpoints
{
    public static async Task<Results<Ok<WorkItemPage>, ValidationProblem, ProblemHttpResult>> List(
        string typeKey, string? status, Guid? before, int? limit, string? filter, string? q, string? sort, string? cursor, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListByTypeAsync(typeKey, new WorkItemQuery(typeKey, null, status, before, limit, filter, q, sort, cursor), cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<WorkItemPage>>(error) : TypedResults.Ok(result.Value);
    }

    public static async Task<Results<Created<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Create(
        string typeKey, CreateWorkItemRequest request, WorkItemService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateByTypeAsync(typeKey, request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<WorkItemDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created(ItemPath(typeKey, created.Item.Id), created.Item);
    }

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Get(
        string typeKey, Guid id, WorkItemService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.GetByTypeAsync(typeKey, id, cancellationToken), response);

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Update(
        string typeKey,
        Guid id,
        [FromBody] JsonObject patch,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        WorkItemService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        Versioned(await service.UpdateByTypeAsync(typeKey, id, patch, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> GetByExternalId(
        string typeKey, string externalId, WorkItemService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.GetByExternalIdAsync(typeKey, externalId, cancellationToken), response);

    public static async Task<Results<Ok<BatchUpsertResponse>, ValidationProblem, ProblemHttpResult>> UpsertBatch(
        string typeKey, BatchUpsertRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.UpsertBatchAsync(typeKey, request, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : WorkItemEndpoints.ToProblem<Ok<BatchUpsertResponse>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<WorkItemDto>, Created<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Upsert(
        string typeKey,
        string externalId,
        [FromBody] JsonObject body,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        [FromHeader(Name = "If-None-Match")] string? ifNoneMatch,
        WorkItemService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpsertByExternalIdAsync(typeKey, externalId, body, ifMatch, ifNoneMatch, cancellationToken);
        if (result.Value is not { } upserted)
        {
            return (result.Error ?? WorkItemError.NotFound).Kind switch
            {
                WorkItemErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: result.Error?.Detail),
                WorkItemErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: result.Error?.Detail),
                WorkItemErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: result.Error?.Detail),
                WorkItemErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: result.Error?.Detail),
                WorkItemErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: result.Error?.Detail),
                _ => TypedResults.ValidationProblem(result.Error?.Errors ?? new Dictionary<string, string[]>()),
            };
        }

        response.Headers.ETag = EntityTag.Format(upserted.Item.Version);
        response.Headers.CacheControl = CacheControlHeaderValue.NoStoreString;
        return upserted.Created
            ? TypedResults.Created(ItemPath(typeKey, upserted.Item.Item.Id), upserted.Item.Item)
            : TypedResults.Ok(upserted.Item.Item);
    }

    public static async Task<Results<Ok<IReadOnlyList<ExternalRefDto>>, ValidationProblem, ProblemHttpResult>> ListExternalRefs(
        Guid id, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListExternalRefsAsync(id, cancellationToken);
        return result.Value is { } refs ? TypedResults.Ok(refs) : ToProblem<Ok<IReadOnlyList<ExternalRefDto>>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<IResult> LiveDocument(TypeApiDocument document, HttpResponse response, CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "private, no-cache";
        return Results.Text((await document.BuildAsync(cancellationToken)).ToJsonString(), "application/json");
    }

    private static string ItemPath(string typeKey, Guid id) => $"/api/v1/types/{Uri.EscapeDataString(typeKey)}/items/{id}";
}
