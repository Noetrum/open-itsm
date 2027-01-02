using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Application;

[JsonConverter(typeof(JsonStringEnumConverter<HomePageKind>))]
public enum HomePageKind
{
    /// <summary>The usual start page: work items or the portal.</summary>
    Default,

    /// <summary>The built-in dashboard.</summary>
    Overview,

    /// <summary>A saved dashboard.</summary>
    Dashboard,
}

/// <param name="DashboardId">Which one; only for <c>Dashboard</c>.</param>
public sealed record HomePageDto(HomePageKind Page, Guid? DashboardId);

/// <param name="DashboardId">Required for <c>Dashboard</c>, and only for that.</param>
public sealed record SetHomePageRequest(HomePageKind Page, Guid? DashboardId = null);

/// <summary>The page each person opens Noetrum with.</summary>
public sealed partial class HomePageService(ServiceDeskDbContext db, ReportSharing sharing, ILogger<HomePageService> logger)
{
    private static readonly HomePageDto Usual = new(HomePageKind.Default, null);

    public async Task<HomePageDto> GetAsync(CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        if (viewer.PersonId is not { } me || await db.HomePages.AsNoTracking().SingleOrDefaultAsync(h => h.PersonId == me, cancellationToken) is not { } home)
        {
            return Usual;
        }

        // One that's no longer shared with them would be an error page on every visit. The choice is kept, in case it's shared again.
        return home.DashboardId is not { } id || await CanSeeAsync(id, viewer, cancellationToken) ? ToDto(home) : Usual;
    }

    public async Task<WorkItemResult<HomePageDto>> SetAsync(SetHomePageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        if (viewer.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("A home page belongs to a person; this caller has no person record.");
        }

        if (!Enum.IsDefined(request.Page))
        {
            return WorkItemError.Invalid("page", "Choose Default, Overview or Dashboard.");
        }

        if (request.Page == HomePageKind.Dashboard != request.DashboardId.HasValue)
        {
            return WorkItemError.Invalid("dashboardId", "Name a dashboard for Dashboard, and only for that.");
        }

        if (request.DashboardId is { } id && !await CanSeeAsync(id, viewer, cancellationToken))
        {
            return WorkItemError.Invalid("dashboardId", "There's no such dashboard, or it isn't shared with you.");
        }

        if (request.Page == HomePageKind.Default)
        {
            await db.HomePages.Where(h => h.PersonId == me).ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            await SaveAsync(me, request.DashboardId, cancellationToken);
        }

        LogChanged(logger, me, request.Page, request.DashboardId);
        return new HomePageDto(request.Page, request.DashboardId);
    }

    private async Task SaveAsync(Guid me, Guid? dashboardId, CancellationToken cancellationToken)
    {
        for (var retried = false; ; retried = true)
        {
            var home = await db.HomePages.SingleOrDefaultAsync(h => h.PersonId == me, cancellationToken);
            if (home is null)
            {
                home = new HomePage(me);
                db.HomePages.Add(home);
            }

            home.Use(dashboardId);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex) when (!retried && (ex is DbUpdateConcurrencyException || ex.IsUniqueViolation()))
            {
                // Another tab added or removed the person's choice in the meantime; the latest one wins.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<bool> CanSeeAsync(Guid id, ReportSharing.Viewer viewer, CancellationToken cancellationToken) =>
        await db.Dashboards.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, cancellationToken) is { } found && viewer.CanSee(found);

    private static HomePageDto ToDto(HomePage home) => new(home.DashboardId is null ? HomePageKind.Overview : HomePageKind.Dashboard, home.DashboardId);

    [LoggerMessage(EventId = 4395, Level = LogLevel.Information, Message = "Person {PersonId} now starts with {Page} (dashboard {DashboardId})")]
    private static partial void LogChanged(ILogger logger, Guid personId, HomePageKind page, Guid? dashboardId);
}
