using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Api;

internal static class AllowListEndpoints
{
    public static async Task<Ok<IReadOnlyList<AllowedOriginDto>>> ListOrigins(AllowListService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListOriginsAsync(cancellationToken));

    public static async Task<Results<Created<AllowedOriginDto>, ValidationProblem, ProblemHttpResult>> AddOrigin(
        AddAllowedOriginRequest request, AllowListService service, CancellationToken cancellationToken)
    {
        var result = await service.AddOriginAsync(request, cancellationToken);
        return result.Error is { } error
            ? ToProblem<Created<AllowedOriginDto>>(error)
            : TypedResults.Created($"/api/v1/integrations/allowed-origins/{result.Value!.Id}", result.Value);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveOrigin(Guid id, AllowListService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RemoveOriginAsync(id, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<AllowedNetworkDto>>, ValidationProblem, ProblemHttpResult>> ListNetworks(
        string? clientId, AllowListService service, CancellationToken cancellationToken)
    {
        var result = await service.ListNetworksAsync(clientId, cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<IReadOnlyList<AllowedNetworkDto>>>(error) : TypedResults.Ok(result.Value);
    }

    public static async Task<Results<Created<AllowedNetworkDto>, ValidationProblem, ProblemHttpResult>> AddNetwork(
        AddAllowedNetworkRequest request, AllowListService service, CancellationToken cancellationToken)
    {
        var result = await service.AddNetworkAsync(request, cancellationToken);
        return result.Error is { } error
            ? ToProblem<Created<AllowedNetworkDto>>(error)
            : TypedResults.Created($"/api/v1/integrations/allowed-networks/{result.Value!.Id}", result.Value);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveNetwork(Guid id, AllowListService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.RemoveNetworkAsync(id, cancellationToken));

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(IntegrationsResult<bool> result) =>
        result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(IntegrationsError error)
        where TSuccess : IResult => error.Kind switch
        {
            IntegrationsErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Detail),
            IntegrationsErrorKind.Forbidden => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Detail),
            IntegrationsErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Detail),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
