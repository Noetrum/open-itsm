using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Cmdb.Application;

namespace Noetrum.Modules.Cmdb.Api;

internal static class SoftwareEndpoints
{
    public static async Task<Results<Ok<ReportSoftwareResponse>, ValidationProblem, ProblemHttpResult>> Report(
        ReportSoftwareRequest request, DiscoveryService service, CancellationToken cancellationToken)
    {
        var result = await service.ReportSoftwareAsync(request, cancellationToken);
        return result.Value is { } response ? TypedResults.Ok(response) : CmdbEndpoints.ToProblem<Ok<ReportSoftwareResponse>>(result.Error);
    }

    public static async Task<Results<Ok<ItemSoftwareDto>, ValidationProblem, ProblemHttpResult>> ForItem(
        Guid id, SoftwareService service, CancellationToken cancellationToken)
    {
        var result = await service.ForItemAsync(id, cancellationToken);
        return result.Value is { } software ? TypedResults.Ok(software) : CmdbEndpoints.ToProblem<Ok<ItemSoftwareDto>>(result.Error);
    }

    public static async Task<Results<Ok<SoftwarePage>, ValidationProblem, ProblemHttpResult>> List(
        string? q, Guid? after, int? limit, SoftwareService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(q, after, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : CmdbEndpoints.ToProblem<Ok<SoftwarePage>>(result.Error);
    }

    public static async Task<Results<Ok<SoftwareDetail>, ValidationProblem, ProblemHttpResult>> Get(
        Guid id, SoftwareService service, CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(id, cancellationToken);
        return result.Value is { } software ? TypedResults.Ok(software) : CmdbEndpoints.ToProblem<Ok<SoftwareDetail>>(result.Error);
    }

    public static async Task<Results<Ok<SoftwareDevicePage>, ValidationProblem, ProblemHttpResult>> ListDevices(
        Guid id, string? version, Guid? after, int? limit, SoftwareService service, CancellationToken cancellationToken)
    {
        var result = await service.ListDevicesAsync(id, version, after, limit, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : CmdbEndpoints.ToProblem<Ok<SoftwareDevicePage>>(result.Error);
    }
}
