using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Integrations.Application;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Integrations.Api;

internal static class IntegrationClientEndpoints
{
    public static async Task<Ok<IReadOnlyList<IntegrationClientDto>>> List(IntegrationClientService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<IntegrationClientDto>, NotFound>> Get(
        string clientId, IntegrationClientService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(clientId, cancellationToken) is not { } found)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(found.Version);
        return TypedResults.Ok(found.Value);
    }

    public static async Task<Results<Created<IntegrationClientDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateIntegrationClientRequest request, IntegrationClientService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Error is { } error || result.Value is not { } created)
        {
            return ToProblem<Created<IntegrationClientDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/integrations/clients/{Uri.EscapeDataString(created.Value.ClientId)}", created.Value);
    }

    public static async Task<Results<Ok<IntegrationClientDto>, ValidationProblem, ProblemHttpResult>> Update(
        string clientId,
        UpdateIntegrationClientRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        IntegrationClientService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        WithETag(await service.UpdateAsync(clientId, request, ifMatch, cancellationToken), response);

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        string clientId, [FromHeader(Name = "If-Match")] string? ifMatch, IntegrationClientService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.DeleteAsync(clientId, ifMatch, cancellationToken));

    public static async Task<Results<Ok<ClientPermissionsDto>, NotFound>> GetPermissions(
        string clientId, IntegrationClientService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetPermissionsAsync(clientId, cancellationToken) is not { } found)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(found.Version);
        return TypedResults.Ok(found.Value);
    }

    public static async Task<Results<Ok<ClientPermissionsDto>, ValidationProblem, ProblemHttpResult>> SetPermissions(
        string clientId,
        SetClientPermissionsRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        IntegrationClientService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        WithETag(await service.SetPermissionsAsync(clientId, request, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<IReadOnlyList<ApiKeyDto>>, ValidationProblem, ProblemHttpResult>> ListKeys(
        string clientId, IntegrationClientService service, CancellationToken cancellationToken)
    {
        var result = await service.ListKeysAsync(clientId, cancellationToken);
        return result.Value is { } keys ? TypedResults.Ok(keys) : ToProblem<Ok<IReadOnlyList<ApiKeyDto>>>(result.Error);
    }

    public static async Task<Results<Created<CreatedApiKeyDto>, ValidationProblem, ProblemHttpResult>> CreateKey(
        string clientId, CreateApiKeyRequest request, IntegrationClientService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateKeyAsync(clientId, request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<CreatedApiKeyDto>>(result.Error);
        }

        // The secret is in this body only; keep it out of caches.
        response.Headers.CacheControl = "no-store";
        return TypedResults.Created($"/api/v1/integrations/clients/{Uri.EscapeDataString(clientId)}/api-keys/{created.ApiKey.Id}", created);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RevokeKey(
        string clientId, Guid id, IntegrationClientService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RevokeKeyAsync(clientId, id, cancellationToken));

    internal static Results<Ok<T>, ValidationProblem, ProblemHttpResult> WithETag<T>(IntegrationsResult<Versioned<T>> result, HttpResponse response)
    {
        if (result.Value is not { } versioned)
        {
            return ToProblem<Ok<T>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(versioned.Version);
        return TypedResults.Ok(versioned.Value);
    }

    internal static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(IntegrationsResult<bool> result) =>
        result.Error is null ? TypedResults.NoContent() : ToProblem<NoContent>(result.Error);

    internal static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(IntegrationsError? error)
        where TSuccess : IResult => error?.Kind switch
        {
            IntegrationsErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            IntegrationsErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            IntegrationsErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            IntegrationsErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Detail),
            IntegrationsErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Detail),
            IntegrationsErrorKind.Validation => TypedResults.ValidationProblem(error.Errors),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError, detail: "The request couldn't be completed."),
        };
}
