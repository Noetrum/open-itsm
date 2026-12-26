using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class ReportEndpoints
{
    public static async Task<Results<Ok<WorkItemReport>, ValidationProblem, ProblemHttpResult>> Summary(
        string? coreType, int? days, WorkItemReportService service, CancellationToken cancellationToken)
    {
        var result = await service.SummaryAsync(coreType, days, cancellationToken);
        return result.Value is { } report ? TypedResults.Ok(report) : ToProblem<Ok<WorkItemReport>>(result.Error ?? WorkItemError.NotFound);
    }
}
