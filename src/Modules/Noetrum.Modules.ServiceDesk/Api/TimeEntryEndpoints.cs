using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class TimeEntryEndpoints
{
    public static async Task<Results<Ok<WorkItemTimeDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, TimeEntryService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Ok<WorkItemTimeDto>, ValidationProblem, ProblemHttpResult>> Log(
        Guid id, LogTimeRequest request, TimeEntryService service, CancellationToken cancellationToken) =>
        ToResult(await service.LogAsync(id, request, cancellationToken));

    public static async Task<Results<Ok<WorkItemTimeDto>, ValidationProblem, ProblemHttpResult>> Remove(
        Guid id, Guid entryId, TimeEntryService service, CancellationToken cancellationToken) =>
        ToResult(await service.RemoveAsync(id, entryId, cancellationToken));

    private static Results<Ok<WorkItemTimeDto>, ValidationProblem, ProblemHttpResult> ToResult(WorkItemResult<WorkItemTimeDto> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : WorkItemEndpoints.ToProblem<Ok<WorkItemTimeDto>>(result.Error ?? WorkItemError.NotFound);
}
