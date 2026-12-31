using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class WorkItemEndpoints
{
    public static async Task<Results<Ok<WorkItemCapabilities>, ValidationProblem, ProblemHttpResult>> Capabilities(
        Guid id, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.GetCapabilitiesAsync(id, cancellationToken);
        return result.Value is { } capabilities ? TypedResults.Ok(capabilities) : ToProblem<Ok<WorkItemCapabilities>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<FulfilmentDto>, ValidationProblem, ProblemHttpResult>> Fulfilment(
        Guid id, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.GetFulfilmentAsync(id, cancellationToken);
        return result.Value is { } fulfilment ? TypedResults.Ok(fulfilment) : ToProblem<Ok<FulfilmentDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Created<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Create(CreateWorkItemRequest request, WorkItemService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Created<WorkItemDto>>(error);
        }

        response.Headers.ETag = EntityTag.Format(result.Value!.Version);
        return TypedResults.Created($"/api/v1/work-items/{result.Value.Item.Id}", result.Value.Item);
    }

    public static async Task<Results<Ok<WorkItemPage>, ValidationProblem, ProblemHttpResult>> List(
        string? typeKey, string? coreType, string? status, Guid? before, int? limit, string? filter, string? q, string? sort, string? cursor, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(new WorkItemQuery(typeKey, coreType, status, before, limit, filter, q, sort, cursor), cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<WorkItemPage>>(error) : TypedResults.Ok(result.Value);
    }

    public static async Task<Results<Ok<WorkItemGroups>, ValidationProblem, ProblemHttpResult>> Groups(
        string? by, string? typeKey, string? coreType, string? status, string? filter, string? q, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.GroupAsync(by, new WorkItemQuery(typeKey, coreType, status, Before: null, Limit: null, filter, q), cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<WorkItemGroups>>(error) : TypedResults.Ok(result.Value);
    }

    /// <summary>The matching items as a CSV attachment.</summary>
    public static async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> Export(
        string? typeKey, string? coreType, string? status, string? filter, string? q, string? sort, WorkItemService service, ICurrentCaller currentCaller, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var result = await service.ExportAsync(new WorkItemQuery(typeKey, coreType, status, Before: null, Limit: null, filter, q, sort), cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<FileContentHttpResult>(error);
        }

        var zone = (await currentCaller.GetAsync(cancellationToken)).TimeZone;
        var name = $"work-items-{LocalDays.DayOf(timeProvider.GetUtcNow(), zone):yyyy-MM-dd}.csv";

        // A byte-order mark tells spreadsheets the file is UTF-8.
        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(WorkItemCsv.Write(result.Value!, zone))).ToArray();
        return TypedResults.File(bytes, "text/csv; charset=utf-8", name);
    }

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, WorkItemService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.GetAsync(id, cancellationToken), response);

    public static async Task<Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id,
        [FromBody] JsonObject patch,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        WorkItemService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        Versioned(await service.UpdateAsync(id, patch, ifMatch, cancellationToken), response);

    public static async Task<Results<Created<NoteDto>, ValidationProblem, ProblemHttpResult>> AddNote(
        Guid id, AddNoteRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.AddNoteAsync(id, request, cancellationToken);
        return result.Value is { } note
            ? TypedResults.Created($"/api/v1/work-items/{id}/notes/{note.Id}", note)
            : ToProblem<Created<NoteDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<NotePage>, ValidationProblem, ProblemHttpResult>> ListNotes(
        Guid id, Guid? before, int? limit, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListNotesAsync(id, before, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<NotePage>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<TimelinePage>, ValidationProblem, ProblemHttpResult>> Timeline(
        Guid id, Guid? before, int? limit, TimelineFilter? show, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.GetTimelineAsync(id, before, limit, show ?? TimelineFilter.All, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<TimelinePage>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<IReadOnlyList<WorkItemRelationDto>>, ValidationProblem, ProblemHttpResult>> ListRelations(
        Guid id, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListRelationsAsync(id, cancellationToken);
        return result.Value is { } relations ? TypedResults.Ok(relations) : ToProblem<Ok<IReadOnlyList<WorkItemRelationDto>>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<WorkItemRelationDto>, ValidationProblem, ProblemHttpResult>> AddRelation(
        Guid id, AddRelationRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.AddRelationAsync(id, request, cancellationToken);
        return result.Value is { } relation ? TypedResults.Ok(relation) : ToProblem<Ok<WorkItemRelationDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveRelation(
        Guid id, Guid relationId, WorkItemService service, CancellationToken cancellationToken) =>
        await service.RemoveRelationAsync(id, relationId, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    internal static Results<Ok<WorkItemDto>, ValidationProblem, ProblemHttpResult> Versioned(WorkItemResult<VersionedWorkItem> result, HttpResponse response)
    {
        if (result.Error is { } error)
        {
            return ToProblem<Ok<WorkItemDto>>(error);
        }

        response.Headers.ETag = EntityTag.Format(result.Value!.Version);
        response.Headers.CacheControl = CacheControlHeaderValue.NoStoreString;
        return TypedResults.Ok(result.Value.Item);
    }

    internal static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(WorkItemError error)
        where TSuccess : IResult => error.Kind switch
        {
            WorkItemErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            WorkItemErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            WorkItemErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Detail),
            WorkItemErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Detail),
            WorkItemErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
