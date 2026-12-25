using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class WorkItemEndpoints
{
    public static async Task<IResult> Create(CreateWorkItemRequest request, WorkItemService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem(error);
        }

        response.Headers.ETag = WorkItemService.FormatETag(result.Value!.Version);
        return TypedResults.Created($"/api/v1/work-items/{result.Value.Item.Id}", result.Value.Item);
    }

    public static async Task<IResult> List(
        string? typeKey, string? coreType, string? status, Guid? before, int? limit, string? filter, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(new WorkItemQuery(typeKey, coreType, status, before, limit, filter), cancellationToken);
        return result.Error is { } error ? ToProblem(error) : TypedResults.Ok(result.Value);
    }

    public static async Task<IResult> Get(Guid id, WorkItemService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.GetAsync(id, cancellationToken), response);

    public static async Task<IResult> Update(
        Guid id,
        [FromBody] JsonObject patch,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        WorkItemService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        Versioned(await service.UpdateAsync(id, patch, ifMatch, cancellationToken), response);

    private static IResult Versioned(WorkItemResult<VersionedWorkItem> result, HttpResponse response)
    {
        if (result.Error is { } error)
        {
            return ToProblem(error);
        }

        response.Headers.ETag = WorkItemService.FormatETag(result.Value!.Version);
        response.Headers.CacheControl = CacheControlHeaderValue.NoStoreString;
        return TypedResults.Ok(result.Value.Item);
    }

    private static IResult ToProblem(WorkItemError error) => error.Kind switch
    {
        WorkItemErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
        WorkItemErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
        WorkItemErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Detail),
        WorkItemErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Detail),
        _ => TypedResults.ValidationProblem(error.Errors),
    };
}
