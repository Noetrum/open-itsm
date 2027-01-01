using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Report">Null when you can't see the report, or it was deleted.</param>
public sealed record DashboardTileDto(Guid ReportId, bool IsWide, SavedReportDto? Report);

/// <param name="Owner">Who made it.</param>
/// <param name="CanEdit">Whether you may change or delete it.</param>
/// <param name="Version">For If-Match.</param>
public sealed record DashboardDto(
    Guid Id, string Name, string? Description, IReadOnlyList<DashboardTileDto> Tiles, ReportSharingDto Sharing, PersonRefDto Owner, bool IsMine, bool CanEdit, DateTimeOffset UpdatedAt, string Version);

/// <param name="Tiles">The reports to show, in order; at most 12.</param>
/// <param name="Sharing">Left out, it's private. Sharing a dashboard doesn't share the reports on it.</param>
public sealed record SaveDashboardRequest(string Name, IReadOnlyList<DashboardTile>? Tiles, string? Description = null, ReportSharingDto? Sharing = null);

/// <summary>Saved reports shown together on a page. See <see cref="ReportSharing"/> for who may do what.</summary>
public sealed partial class DashboardService(ServiceDeskDbContext db, SavedReportService reports, ReportSharing sharing, IDirectory directory, TimeProvider timeProvider, ILogger<DashboardService> logger)
{
    private static readonly WorkItemError Missing = WorkItemError.Missing("There's no such dashboard, or it isn't shared with you.");
    private static readonly WorkItemError Changed = WorkItemError.PreconditionFailedBecause("The dashboard changed since you read it. Reload it and try again.");

    public async Task<IReadOnlyList<DashboardDto>> ListAsync(CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        var visible = await ReportSharing.ListVisibleAsync(db.Dashboards, viewer, cancellationToken);
        return await ToDtosAsync([.. visible.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id)], viewer, cancellationToken);
    }

    public async Task<WorkItemResult<DashboardDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        return await db.Dashboards.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } found && viewer.CanSee(found)
            ? (await ToDtosAsync([found], viewer, cancellationToken))[0]
            : Missing;
    }

    public async Task<WorkItemResult<DashboardDto>> CreateAsync(SaveDashboardRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        if (viewer.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("Saved dashboards belong to a person; this caller has no person record.");
        }

        // Concurrent creates could pass this check together and overshoot by a few; the limit only bounds storage.
        if (await db.Dashboards.CountAsync(r => r.OwnerId == me, cancellationToken) >= Dashboard.MaxPerOwner)
        {
            return WorkItemError.Conflict($"You can save at most {Dashboard.MaxPerOwner} dashboards. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var created = new Dashboard(OrderedIds.Next(now), me, now);
        db.Dashboards.Add(created);
        return await WriteAsync(created, request, viewer, wasShared: false, cancellationToken);
    }

    public async Task<WorkItemResult<DashboardDto>> UpdateAsync(Guid id, SaveDashboardRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        var found = await FindForWriteAsync(id, ifMatch, viewer, cancellationToken);
        return found.Value is { } existing ? await WriteAsync(existing, request, viewer, existing.IsShared, cancellationToken) : found.Error!;
    }

    public async Task<WorkItemError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, await sharing.GetViewerAsync(cancellationToken), cancellationToken);
        if (found.Value is not { } existing)
        {
            return found.Error;
        }

        db.Dashboards.Remove(existing);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogDeleted(logger, id);
        return null;
    }

    private async Task<WorkItemResult<DashboardDto>> WriteAsync(Dashboard dashboard, SaveDashboardRequest request, ReportSharing.Viewer viewer, bool wasShared, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > SavedReport.NameMaxLength || request.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name is required, of at most {SavedReport.NameMaxLength} characters."];
        }

        if (request.Description?.Trim().Length > SavedReport.DescriptionMaxLength)
        {
            errors["description"] = [$"Use at most {SavedReport.DescriptionMaxLength} characters."];
        }

        var tiles = request.Tiles ?? [];
        if (tiles.Count > Dashboard.MaxTiles || tiles.Any(t => t is null) || tiles.DistinctBy(t => t.ReportId).Count() != tiles.Count)
        {
            errors["tiles"] = [$"Show at most {Dashboard.MaxTiles} reports, each once."];
        }
        else
        {
            // One that was there already may stay, whether or not this person can see it.
            var added = tiles.Select(t => t.ReportId).Except(dashboard.Tiles.Select(t => t.ReportId)).ToList();
            if ((await reports.GetVisibleAsync(added, viewer, cancellationToken)).Count != added.Count)
            {
                errors["tiles"] = ["One of these reports doesn't exist, or isn't shared with you."];
            }
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        var (isShared, roles, refused) = await sharing.ReadAsync(request.Sharing, viewer, dashboard, cancellationToken);
        if (refused is not null)
        {
            return refused;
        }

        if (isShared && !wasShared && await db.Dashboards.CountAsync(r => r.IsShared, cancellationToken) >= SavedReport.MaxShared)
        {
            return WorkItemError.Conflict($"At most {SavedReport.MaxShared} dashboards can be shared. Delete one that isn't used any more first.");
        }

        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        dashboard.Replace(request.Name.Trim(), description, tiles, isShared, roles, timeProvider.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogSaved(logger, dashboard.Id, isShared);
        return (await ToDtosAsync([dashboard], viewer, cancellationToken))[0];
    }

    private async Task<WorkItemResult<Dashboard>> FindForWriteAsync(Guid id, string? ifMatch, ReportSharing.Viewer viewer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (await db.Dashboards.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is not { } found || !viewer.CanSee(found))
        {
            return Missing;
        }

        if (!viewer.CanEdit(found))
        {
            return WorkItemError.Forbidden("Changing a shared dashboard requires reports.share.");
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == found.Version ? found : Changed;
    }

    private async Task<IReadOnlyList<DashboardDto>> ToDtosAsync(List<Dashboard> dashboards, ReportSharing.Viewer viewer, CancellationToken cancellationToken)
    {
        var people = await directory.GetPeopleAsync(dashboards.Select(r => r.OwnerId).ToHashSet(), cancellationToken);
        var shown = await reports.GetVisibleAsync([.. dashboards.SelectMany(d => d.Tiles).Select(t => t.ReportId).Distinct()], viewer, cancellationToken);
        return
        [
            .. dashboards.Select(r => new DashboardDto(
                r.Id, r.Name, r.Description, [.. r.Tiles.Select(t => new DashboardTileDto(t.ReportId, t.IsWide, shown.GetValueOrDefault(t.ReportId)))], ReportSharingDto.Of(r),
                new PersonRefDto(r.OwnerId, people.TryGetValue(r.OwnerId, out var owner) ? owner.DisplayName : "Unknown person"),
                r.OwnerId == viewer.PersonId, viewer.CanEdit(r), r.UpdatedAt, EntityTag.Format(r.Version))),
        ];
    }

    [LoggerMessage(EventId = 4393, Level = LogLevel.Information, Message = "Dashboard {DashboardId} saved (shared: {IsShared})")]
    private static partial void LogSaved(ILogger logger, Guid dashboardId, bool isShared);

    [LoggerMessage(EventId = 4394, Level = LogLevel.Information, Message = "Dashboard {DashboardId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid dashboardId);
}
