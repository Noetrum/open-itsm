using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Cmdb.Application;

namespace Noetrum.Modules.Cmdb.Api;

internal static class DiscoveryEndpoints
{
    public static async Task<Results<Ok<CiBatchUpsertResponse>, ValidationProblem, ProblemHttpResult>> Report(
        ReportDevicesRequest request, DiscoveryService service, CancellationToken cancellationToken)
    {
        var result = await service.ReportAsync(request, cancellationToken);
        return result.Value is { } response ? TypedResults.Ok(response) : CmdbEndpoints.ToProblem<Ok<CiBatchUpsertResponse>>(result.Error);
    }

    public static async Task<Results<Ok<SyncedItemPage>, ValidationProblem, ProblemHttpResult>> List(
        Guid? after, int? limit, DiscoveryService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(after, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : CmdbEndpoints.ToProblem<Ok<SyncedItemPage>>(result.Error);
    }

    public static async Task<Results<Ok<ReportMissingItemsResponse>, ValidationProblem, ProblemHttpResult>> ReportMissing(
        ReportMissingDevicesRequest request, DiscoveryService service, CancellationToken cancellationToken)
    {
        var result = await service.ReportMissingAsync(request, cancellationToken);
        return result.Value is { } response ? TypedResults.Ok(response) : CmdbEndpoints.ToProblem<Ok<ReportMissingItemsResponse>>(result.Error);
    }
}
