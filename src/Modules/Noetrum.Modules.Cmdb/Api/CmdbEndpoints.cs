using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Cmdb.Api;

internal static class CmdbEndpoints
{
    public static async Task<Results<Ok<CiHistoryPage>, ValidationProblem, ProblemHttpResult>> History(
        Guid id, Guid? before, int? limit, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.GetHistoryAsync(id, before, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<CiHistoryPage>>(result.Error);
    }

    public static async Task<Results<Ok<ConfigurationItemPage>, ValidationProblem, ProblemHttpResult>> List(
        string? type, CiStatus? status, string? q, Guid? before, int? limit, DateTimeOffset? seenBefore, bool? expiring, string? filter, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(new ConfigurationItemQuery(type, status, q, before, limit, seenBefore, expiring ?? false, filter), cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<ConfigurationItemPage>>(result.Error);
    }

    public static async Task<Results<Ok<ConfigurationItemDto>, NotFound>> Get(Guid id, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(id, cancellationToken) is not { } item)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Results<Created<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateConfigurationItemRequest request, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<ConfigurationItemDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/cmdb/items/{created.Item.Id}", created.Item);
    }

    public static async Task<Results<Ok<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, UpdateConfigurationItemRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, ifMatch, cancellationToken);
        if (result.Value is not { } updated)
        {
            return ToProblem<Ok<ConfigurationItemDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(updated.Version);
        return TypedResults.Ok(updated.Item);
    }

    public static async Task<Results<Ok<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> GetExternal(
        string externalId, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.GetByExternalIdAsync(externalId, cancellationToken);
        if (result.Value is not { } item)
        {
            return ToProblem<Ok<ConfigurationItemDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Results<Created<ConfigurationItemDto>, Ok<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> UpsertExternal(
        string externalId, CreateConfigurationItemRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpsertByExternalIdAsync(externalId, request, ifMatch, cancellationToken);
        if (result.Value is not { } upserted)
        {
            return ToProblem<Created<ConfigurationItemDto>>(result.Error) switch
            {
                { Result: ValidationProblem invalid } => invalid,
                { Result: ProblemHttpResult problem } => problem,
                _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
            };
        }

        response.Headers.ETag = EntityTag.Format(upserted.Item.Version);
        return upserted.Created
            ? TypedResults.Created($"/api/v1/cmdb/items/{upserted.Item.Item.Id}", upserted.Item.Item)
            : TypedResults.Ok(upserted.Item.Item);
    }

    public static async Task<Results<Ok<IReadOnlyList<RelationshipDto>>, ValidationProblem, ProblemHttpResult>> ListRelationships(
        Guid id, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.ListRelationshipsAsync(id, cancellationToken);
        return result.Value is { } list ? TypedResults.Ok(list) : ToProblem<Ok<IReadOnlyList<RelationshipDto>>>(result.Error);
    }

    public static async Task<Results<Ok<ImpactDto>, ValidationProblem, NotFound>> GetItemImpact(
        Guid id, CiImpactService service, CancellationToken cancellationToken, ImpactDirection direction = ImpactDirection.Affects) =>
        !Enum.IsDefined(direction) ? UnknownDirection()
        : await service.OfItemAsync(id, direction, cancellationToken) is { } map ? TypedResults.Ok(map) : TypedResults.NotFound();

    public static async Task<Results<Ok<ImpactDto>, ValidationProblem, NotFound>> GetWorkItemImpact(
        Guid id, CiImpactService service, CancellationToken cancellationToken, ImpactDirection direction = ImpactDirection.Affects) =>
        !Enum.IsDefined(direction) ? UnknownDirection()
        : await service.OfWorkItemAsync(id, direction, cancellationToken) is { } map ? TypedResults.Ok(map) : TypedResults.NotFound();

    private static ValidationProblem UnknownDirection() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["direction"] = [$"Direction must be one of {string.Join(", ", Enum.GetNames<ImpactDirection>())}."] });

    public static async Task<Results<Created<RelationshipDto>, ValidationProblem, ProblemHttpResult>> AddRelationship(
        Guid id, CreateRelationshipRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.AddRelationshipAsync(id, request, cancellationToken);
        return result.Value is { } added
            ? TypedResults.Created($"/api/v1/cmdb/items/{id}/relationships", added)
            : ToProblem<Created<RelationshipDto>>(result.Error);
    }

    public static async Task<Results<NoContent, NotFound>> RemoveRelationship(Guid relationshipId, CmdbService service, CancellationToken cancellationToken) =>
        await service.RemoveRelationshipAsync(relationshipId, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<Ok<IReadOnlyList<LinkedWorkItemDto>>, NotFound>> ListWorkItems(Guid id, WorkItemLinkService service, CancellationToken cancellationToken) =>
        await service.ListForItemAsync(id, cancellationToken) is { } list ? TypedResults.Ok(list) : TypedResults.NotFound();

    public static async Task<Results<Ok<IReadOnlyList<ConfigurationItemSummaryDto>>, NotFound>> ListForWorkItem(Guid id, WorkItemLinkService service, CancellationToken cancellationToken) =>
        await service.ListForWorkItemAsync(id, cancellationToken) is { } list ? TypedResults.Ok(list) : TypedResults.NotFound();

    public static async Task<Results<Ok<ConfigurationItemSummaryDto>, ValidationProblem, ProblemHttpResult>> Link(
        Guid id, Guid itemId, WorkItemLinkService service, CancellationToken cancellationToken)
    {
        var result = await service.LinkAsync(id, itemId, cancellationToken);
        return result.Value is { } linked ? TypedResults.Ok(linked) : ToProblem<Ok<ConfigurationItemSummaryDto>>(result.Error);
    }

    public static async Task<Results<NoContent, NotFound>> Unlink(Guid id, Guid itemId, WorkItemLinkService service, CancellationToken cancellationToken) =>
        await service.UnlinkAsync(id, itemId, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<Ok<CiImportResult>, ValidationProblem, ProblemHttpResult>> Import(
        ImportConfigurationItemsRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.ImportAsync(request, cancellationToken);
        return result.Value is { } imported ? TypedResults.Ok(imported) : ToProblem<Ok<CiImportResult>>(result.Error);
    }

    public static async Task<Results<Ok<CiBatchUpsertResponse>, ValidationProblem, ProblemHttpResult>> UpsertBatch(
        CiBatchUpsertRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.UpsertBatchAsync(request, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<CiBatchUpsertResponse>>(result.Error);
    }

    public static async Task<Results<Ok<SyncedItemPage>, ValidationProblem, ProblemHttpResult>> ListSynced(
        Guid? after, int? limit, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.ListSyncedAsync(after, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<SyncedItemPage>>(result.Error);
    }

    public static async Task<Results<Ok<ReportMissingItemsResponse>, ValidationProblem, ProblemHttpResult>> ReportMissing(
        ReportMissingItemsRequest request, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.ReportMissingAsync(request, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<ReportMissingItemsResponse>>(result.Error);
    }

    public static async Task<Results<Ok<ConfigurationItemDto>, ValidationProblem, ProblemHttpResult>> UnlinkExternal(
        Guid id, string? source, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.UnlinkExternalAsync(id, source, ifMatch, cancellationToken);
        if (result.Value is not { } item)
        {
            return ToProblem<Ok<ConfigurationItemDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Ok<IReadOnlyList<IdentificationRulesDto>>> ListIdentificationRules(CmdbService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListIdentificationRulesAsync(cancellationToken));

    public static async Task<Results<Ok<IdentificationRulesDto>, ValidationProblem, ProblemHttpResult>> GetIdentificationRules(
        string typeKey, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.GetIdentificationRulesAsync(typeKey, cancellationToken);
        if (result.Value is not { } rules)
        {
            return ToProblem<Ok<IdentificationRulesDto>>(result.Error);
        }

        if (rules.Version is { } version)
        {
            response.Headers.ETag = EntityTag.Format(version);
        }

        return TypedResults.Ok(rules.Rules);
    }

    public static async Task<Results<Ok<IdentificationRulesDto>, ValidationProblem, ProblemHttpResult>> SetIdentificationRules(
        string typeKey, SetIdentificationRulesRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.SetIdentificationRulesAsync(typeKey, request, ifMatch, cancellationToken);
        if (result.Value is not { } rules)
        {
            return ToProblem<Ok<IdentificationRulesDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(rules.Version!.Value);
        return TypedResults.Ok(rules.Rules);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteIdentificationRules(
        string typeKey, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteIdentificationRulesAsync(typeKey, ifMatch, cancellationToken);
        return result.Error is null ? TypedResults.NoContent() : ToProblem<NoContent>(result.Error);
    }

    public static async Task<Ok<IReadOnlyList<SourcePrecedenceDto>>> ListSourcePrecedence(CmdbService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListSourcePrecedenceAsync(cancellationToken));

    public static async Task<Results<Ok<SourcePrecedenceDto>, ValidationProblem, ProblemHttpResult>> GetSourcePrecedence(
        string typeKey, CmdbService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.GetSourcePrecedenceAsync(typeKey, cancellationToken);
        if (result.Value is not { } precedence)
        {
            return ToProblem<Ok<SourcePrecedenceDto>>(result.Error);
        }

        if (precedence.Version is { } version)
        {
            response.Headers.ETag = EntityTag.Format(version);
        }

        return TypedResults.Ok(precedence.Precedence);
    }

    public static async Task<Results<Ok<SourcePrecedenceDto>, ValidationProblem, ProblemHttpResult>> SetSourcePrecedence(
        string typeKey, SetSourcePrecedenceRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.SetSourcePrecedenceAsync(typeKey, request, ifMatch, cancellationToken);
        if (result.Value is not { } precedence)
        {
            return ToProblem<Ok<SourcePrecedenceDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(precedence.Version!.Value);
        return TypedResults.Ok(precedence.Precedence);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteSourcePrecedence(
        string typeKey, [FromHeader(Name = "If-Match")] string? ifMatch, CmdbService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteSourcePrecedenceAsync(typeKey, ifMatch, cancellationToken);
        return result.Error is null ? TypedResults.NoContent() : ToProblem<NoContent>(result.Error);
    }

    public static async Task<Ok<IReadOnlyList<string>>> ListSources(CmdbService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListSourcesAsync(cancellationToken));

    /// <summary>Maps a failed result; a missing error (which shouldn't happen) is a server error rather than a success.</summary>
    internal static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(CmdbError? error)
        where TSuccess : IResult => error?.Kind switch
        {
            CmdbErrorKind.Validation => TypedResults.ValidationProblem(error.Errors),
            CmdbErrorKind.NotFound => Problem(StatusCodes.Status404NotFound, error),
            CmdbErrorKind.Forbidden => Problem(StatusCodes.Status403Forbidden, error),
            CmdbErrorKind.Conflict => Problem(StatusCodes.Status409Conflict, error),
            CmdbErrorKind.PreconditionRequired => Problem(StatusCodes.Status428PreconditionRequired, error),
            CmdbErrorKind.PreconditionFailed => Problem(StatusCodes.Status412PreconditionFailed, error),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
        };

    internal static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(CmdbResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error);

    private static ProblemHttpResult Problem(int status, CmdbError error) =>
        TypedResults.Problem(statusCode: status, detail: error.Errors.Values.First()[0]);
}
