using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class CatalogEndpoints
{
    public static async Task<Ok<IReadOnlyList<CatalogOfferDto>>> ListOffers(CatalogRequestService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<CatalogOfferDto>, ProblemHttpResult>> GetOffer(string key, CatalogRequestService service, CancellationToken cancellationToken) =>
        await service.GetAsync(key, cancellationToken) is { } offer ? TypedResults.Ok(offer) : Missing(key);

    public static async Task<Results<Created<WorkItemDto>, ValidationProblem, ProblemHttpResult>> Submit(
        string key, SubmitCatalogRequest request, CatalogRequestService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.SubmitAsync(key, request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<WorkItemDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/work-items/{created.Item.Id}", created.Item);
    }

    public static async Task<Ok<IReadOnlyList<CatalogItemDto>>> List(CatalogItemService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Ok<IReadOnlyList<CatalogPolicyDto>>> ListPolicies(CatalogItemService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListPoliciesAsync(cancellationToken));

    public static async Task<Results<Ok<CatalogItemDto>, ProblemHttpResult>> Get(string key, CatalogItemService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } item)
        {
            return Missing(key);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Results<Created<CatalogItemDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateCatalogItemRequest request, CatalogItemService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } item)
        {
            return ToProblem<Created<CatalogItemDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Created($"/api/v1/catalog-items/{item.Item.Key}", item.Item);
    }

    public static async Task<Results<Ok<CatalogItemDto>, ValidationProblem, ProblemHttpResult>> Update(
        string key, SaveCatalogItemRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CatalogItemService service, HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } item)
        {
            return ToProblem<Ok<CatalogItemDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(item.Version);
        return TypedResults.Ok(item.Item);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, CatalogItemService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(key, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static ProblemHttpResult Missing(string key) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Catalog item '{key}' does not exist.");
}
