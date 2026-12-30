using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Api;

internal static class AgentEndpoints
{
    public static async Task<Results<Ok<AgentKeyDto>, ValidationProblem, ProblemHttpResult>> Enrol(
        EnrolAgentRequest request, AgentService service, HttpResponse response, CancellationToken cancellationToken) =>
        WithKey(await service.EnrolAsync(request, cancellationToken), response);

    public static async Task<Results<Ok<AgentKeyDto>, ValidationProblem, ProblemHttpResult>> Renew(
        AgentService service, HttpResponse response, CancellationToken cancellationToken) =>
        WithKey(await service.RenewAsync(cancellationToken), response);

    public static async Task<Results<Ok<EnrolledAgentPage>, ValidationProblem, ProblemHttpResult>> List(
        string clientId, string? search, Guid? after, int? limit, AgentService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(clientId, search, after, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : IntegrationClientEndpoints.ToProblem<Ok<EnrolledAgentPage>>(result.Error);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Block(
        string clientId, Guid id, AgentService service, CancellationToken cancellationToken) =>
        IntegrationClientEndpoints.ToNoContent(await service.BlockAsync(clientId, id, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Release(
        string clientId, Guid id, AgentService service, CancellationToken cancellationToken) =>
        IntegrationClientEndpoints.ToNoContent(await service.ReleaseAsync(clientId, id, cancellationToken));

    private static Results<Ok<AgentKeyDto>, ValidationProblem, ProblemHttpResult> WithKey(IntegrationsResult<AgentKeyDto> result, HttpResponse response)
    {
        if (result.Value is not { } issued)
        {
            return IntegrationClientEndpoints.ToProblem<Ok<AgentKeyDto>>(result.Error);
        }

        // The secret is in this body only; keep it out of caches.
        response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(issued);
    }
}
