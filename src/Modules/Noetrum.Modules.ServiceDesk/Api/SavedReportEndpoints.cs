using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class SavedReportEndpoints
{
    public static async Task<Ok<IReadOnlyList<SavedReportDto>>> List(SavedReportService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<SavedReportDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, SavedReportService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Created<SavedReportDto>, ValidationProblem, ProblemHttpResult>> Create(SaveReportRequest request, SavedReportService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } value
            ? TypedResults.Created($"/api/v1/saved-reports/{value.Id}", value)
            : ToProblem<Created<SavedReportDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<SavedReportDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveReportRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, SavedReportService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, SavedReportService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    public static async Task<Results<Ok<ReportFigures>, ValidationProblem, ProblemHttpResult>> Preview(ReportDefinition definition, ReportFigureService service, CancellationToken cancellationToken) =>
        ToOk(await service.RunAsync(definition, cancellationToken));

    public static async Task<Results<Ok<ReportFigures>, ValidationProblem, ProblemHttpResult>> Figures(Guid id, SavedReportService service, CancellationToken cancellationToken) =>
        ToOk(await service.RunAsync(id, cancellationToken));

    public static async Task<Ok<IReadOnlyList<RoleName>>> ListRoles(ReportSharing sharing, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sharing.ListRolesAsync(cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(WorkItemResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
