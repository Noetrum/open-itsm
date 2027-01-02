using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Api;

namespace Noetrum.Modules.ServiceDesk;

public static partial class ServiceDeskModule
{
    private static void MapSavedReports(IEndpointRouteBuilder api)
    {
        var reports = api.MapGroup("/saved-reports").WithTags("Reports");

        reports.MapGet("/", SavedReportEndpoints.List)
            .WithName("ListSavedReports")
            .WithSummary("Your saved reports and those shared with you, by name.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapPost("/", SavedReportEndpoints.Create)
            .WithName("CreateSavedReport")
            .WithSummary("Save a report, for yourself or shared with others. Sharing requires reports.share.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapPost("/preview", SavedReportEndpoints.Preview)
            .WithName("PreviewReport")
            .WithSummary("The figures a report would show you now, without saving it. Days are those of the time zone the X-Time-Zone header names, else UTC.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapGet("/{id:guid}", SavedReportEndpoints.Get)
            .WithName("GetSavedReport")
            .WithSummary("A saved report, without figures.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapGet("/{id:guid}/figures", SavedReportEndpoints.Figures)
            .WithName("GetReportFigures")
            .WithSummary("A saved report's figures as of now, over the work items you can both report on and read, whoever made it. "
                + "Days are those of the time zone the X-Time-Zone header names, else UTC.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapPut("/{id:guid}", SavedReportEndpoints.Update)
            .WithName("UpdateSavedReport")
            .WithSummary("Replace a saved report: your own, or with reports.share any shared one. Requires If-Match.")
            .RequirePermission(CorePermissions.ReportsRead);

        reports.MapDelete("/{id:guid}", SavedReportEndpoints.Delete)
            .WithName("DeleteSavedReport")
            .WithSummary("Delete a saved report: your own, or with reports.share any shared one. Dashboards show it's gone. Requires If-Match.")
            .RequirePermission(CorePermissions.ReportsRead);

        api.MapGet("/report-roles", SavedReportEndpoints.ListRoles)
            .WithTags("Reports")
            .WithName("ListReportRoles")
            .WithSummary("The roles a report or dashboard can be shared with.")
            .RequirePermission(CorePermissions.ReportsShare);

        var dashboards = api.MapGroup("/dashboards").WithTags("Reports");

        dashboards.MapGet("/", DashboardEndpoints.List)
            .WithName("ListDashboards")
            .WithSummary("Your dashboards and those shared with you, by name.")
            .RequirePermission(CorePermissions.ReportsRead);

        dashboards.MapPost("/", DashboardEndpoints.Create)
            .WithName("CreateDashboard")
            .WithSummary("Create a dashboard of up to 12 saved reports. Sharing requires reports.share, and doesn't share the reports on it.")
            .RequirePermission(CorePermissions.ReportsRead);

        dashboards.MapGet("/{id:guid}", DashboardEndpoints.Get)
            .WithName("GetDashboard")
            .WithSummary("A dashboard with its reports, without figures. Reports you can't see are null.")
            .RequirePermission(CorePermissions.ReportsRead);

        dashboards.MapPut("/{id:guid}", DashboardEndpoints.Update)
            .WithName("UpdateDashboard")
            .WithSummary("Replace a dashboard: your own, or with reports.share any shared one. Requires If-Match.")
            .RequirePermission(CorePermissions.ReportsRead);

        dashboards.MapDelete("/{id:guid}", DashboardEndpoints.Delete)
            .WithName("DeleteDashboard")
            .WithSummary("Delete a dashboard: your own, or with reports.share any shared one. Its reports stay. Requires If-Match.")
            .RequirePermission(CorePermissions.ReportsRead);

        var home = api.MapGroup("/me/home-page").WithTags("Reports");

        home.MapGet("/", HomePageEndpoints.Get)
            .WithName("GetMyHomePage")
            .WithSummary("The dashboard you chose to open Noetrum with. Default when there's none, or you can't see it any more.")
            .RequirePermission(CorePermissions.ReportsRead);

        home.MapPut("/", HomePageEndpoints.Set)
            .WithName("SetMyHomePage")
            .WithSummary("Open Noetrum with the built-in dashboard, a saved one you can see, or the usual start page.")
            .RequirePermission(CorePermissions.ReportsRead);
    }
}
