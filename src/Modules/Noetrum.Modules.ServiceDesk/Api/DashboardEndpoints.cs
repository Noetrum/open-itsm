using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class DashboardEndpoints
{
    public static async Task<Ok<IReadOnlyList<DashboardDto>>> List(DashboardService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<DashboardDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, DashboardService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Created<DashboardDto>, ValidationProblem, ProblemHttpResult>> Create(SaveDashboardRequest request, DashboardService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } value
            ? TypedResults.Created($"/api/v1/dashboards/{value.Id}", value)
            : ToProblem<Created<DashboardDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<DashboardDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveDashboardRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, DashboardService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, DashboardService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(WorkItemResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
