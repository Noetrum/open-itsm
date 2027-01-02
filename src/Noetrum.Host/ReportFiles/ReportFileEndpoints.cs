using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Host.ReportFiles;

internal static class ReportFileEndpoints
{
    private const int MaxFileBytes = 1024 * 1024;

    public static IServiceCollection AddReportFiles(this IServiceCollection services) => services.AddScoped<ReportFileService>();

    public static IEndpointRouteBuilder MapReportFileEndpoints(this IEndpointRouteBuilder api)
    {
        var reports = api.MapGroup("/saved-reports").WithTags("Reports");

        reports.MapGet("/export", Export)
            .WithName("ExportSavedReports")
            .WithSummary("Saved reports and dashboards as one document without figures, to import elsewhere: those shared with everyone, with level=Roles also those shared with roles, "
                + "and with level=All everything you can see. People in conditions are named by email address only for holders of people.manage.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapPost("/import", Import)
            .WithName("ImportSavedReports")
            .WithSummary("Add a document's reports and dashboards as your own: all of them or, if any is refused, none. Nothing is overwritten, and what you already have is skipped. "
                + "They're private unless sharing=AsFile, which requires reports.share. With dryRun=true, only report what would happen.")
            .WithMetadata(new RequestSizeLimitAttribute(MaxFileBytes))
            .RequirePermission(CorePermissions.ReportsRead);

        return api;
    }

    public static async Task<Results<Ok<ReportFile>, ValidationProblem>> Export(
        [FromServices] ReportFileService service, CancellationToken cancellationToken, ReportExportLevel level = ReportExportLevel.Everyone) =>
        Enum.IsDefined(level)
            ? TypedResults.Ok(await service.ExportAsync(level, cancellationToken))
            : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["level"] = ["Level must be Everyone, Roles or All."] });

    /// <summary>200 when applied or for a dry run; 422 with the same report when something was refused.</summary>
    public static async Task<Results<Ok<ReportImportResult>, UnprocessableEntity<ReportImportResult>, ValidationProblem, ProblemHttpResult>> Import(
        ReportFile file,
        [FromServices] ReportFileService service,
        CancellationToken cancellationToken,
        bool dryRun = false,
        ReportImportSharing sharing = ReportImportSharing.Private)
    {
        if (!Enum.IsDefined(sharing))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["sharing"] = ["Sharing must be Private or AsFile."] });
        }

        var result = await service.ImportAsync(file, dryRun, sharing, cancellationToken);
        if (result.Error is { } error)
        {
            return error.Kind == WorkItemErrorKind.Forbidden
                ? TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: error.Errors.Values.First()[0])
                : TypedResults.ValidationProblem(error.Errors);
        }

        return result.Value!.Applied || dryRun ? TypedResults.Ok(result.Value) : TypedResults.UnprocessableEntity(result.Value);
    }
}
