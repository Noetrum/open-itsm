using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Owner">Who made it.</param>
/// <param name="CanEdit">Whether you may change or delete it.</param>
/// <param name="Version">For If-Match.</param>
public sealed record SavedReportDto(
    Guid Id, string Name, string? Description, ReportDefinition Definition, ReportSharingDto Sharing, PersonRefDto Owner, bool IsMine, bool CanEdit, DateTimeOffset UpdatedAt, string Version);

/// <param name="Sharing">Left out, it's private.</param>
public sealed record SaveReportRequest(string Name, ReportDefinition? Definition, string? Description = null, ReportSharingDto? Sharing = null);

/// <summary>Reports people put together, save and share. See <see cref="ReportSharing"/> for who may do what.</summary>
public sealed partial class SavedReportService(ServiceDeskDbContext db, ReportFigureService figures, ReportSharing sharing, IDirectory directory, TimeProvider timeProvider, ILogger<SavedReportService> logger)
{
    private static readonly WorkItemError Missing = WorkItemError.Missing("There's no such report, or it isn't shared with you.");
    private static readonly WorkItemError Changed = WorkItemError.PreconditionFailedBecause("The report changed since you read it. Reload it and try again.");

    public async Task<IReadOnlyList<SavedReportDto>> ListAsync(CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        var visible = await ReportSharing.ListVisibleAsync(db.SavedReports, viewer, cancellationToken);
        return await ToDtosAsync([.. visible.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id)], viewer, cancellationToken);
    }

    public async Task<WorkItemResult<SavedReportDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        return await db.SavedReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } found && viewer.CanSee(found)
            ? (await ToDtosAsync([found], viewer, cancellationToken))[0]
            : Missing;
    }

    public async Task<WorkItemResult<SavedReportDto>> CreateAsync(SaveReportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        if (viewer.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("Saved reports belong to a person; this caller has no person record.");
        }

        // Concurrent creates could pass this check together and overshoot by a few; the limit only bounds storage.
        if (await db.SavedReports.CountAsync(r => r.OwnerId == me, cancellationToken) >= SavedReport.MaxPerOwner)
        {
            return WorkItemError.Conflict($"You can save at most {SavedReport.MaxPerOwner} reports. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var created = new SavedReport(OrderedIds.Next(now), me, now);
        db.SavedReports.Add(created);
        return await WriteAsync(created, request, viewer, wasShared: false, cancellationToken);
    }

    public async Task<WorkItemResult<SavedReportDto>> UpdateAsync(Guid id, SaveReportRequest request, string? ifMatch, CancellationToken cancellationToken)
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

        db.SavedReports.Remove(existing);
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

    /// <summary>The report's figures for whoever asks, over what they can see themselves.</summary>
    public async Task<WorkItemResult<ReportFigures>> RunAsync(Guid id, CancellationToken cancellationToken)
    {
        var viewer = await sharing.GetViewerAsync(cancellationToken);
        return await db.SavedReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } found && viewer.CanSee(found)
            ? await figures.RunAsync(found.Definition, cancellationToken)
            : Missing;
    }

    /// <summary>Those of the reports the viewer can see.</summary>
    internal async Task<Dictionary<Guid, SavedReportDto>> GetVisibleAsync(IReadOnlyCollection<Guid> ids, ReportSharing.Viewer viewer, CancellationToken cancellationToken)
    {
        var visible = await ReportSharing.ListVisibleAsync(db.SavedReports.Where(r => ids.Contains(r.Id)), viewer, cancellationToken);
        return (await ToDtosAsync(visible, viewer, cancellationToken)).ToDictionary(r => r.Id);
    }

    private async Task<WorkItemResult<SavedReportDto>> WriteAsync(SavedReport report, SaveReportRequest request, ReportSharing.Viewer viewer, bool wasShared, CancellationToken cancellationToken)
    {
        var errors = request.Definition is { } given ? figures.Check(given) : new Dictionary<string, string[]>(StringComparer.Ordinal) { ["definition"] = ["Say what to report."] };
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > SavedReport.NameMaxLength || request.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name is required, of at most {SavedReport.NameMaxLength} characters."];
        }

        if (request.Description?.Trim().Length > SavedReport.DescriptionMaxLength)
        {
            errors["description"] = [$"Use at most {SavedReport.DescriptionMaxLength} characters."];
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        var (isShared, roles, refused) = await sharing.ReadAsync(request.Sharing, viewer, report, cancellationToken);
        if (refused is not null)
        {
            return refused;
        }

        if (isShared && !wasShared && await db.SavedReports.CountAsync(r => r.IsShared, cancellationToken) >= SavedReport.MaxShared)
        {
            return WorkItemError.Conflict($"At most {SavedReport.MaxShared} reports can be shared. Delete one that isn't used any more first.");
        }

        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        report.Replace(request.Name.Trim(), description, request.Definition!, isShared, roles, timeProvider.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogSaved(logger, report.Id, isShared);
        return (await ToDtosAsync([report], viewer, cancellationToken))[0];
    }

    private async Task<WorkItemResult<SavedReport>> FindForWriteAsync(Guid id, string? ifMatch, ReportSharing.Viewer viewer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (await db.SavedReports.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is not { } found || !viewer.CanSee(found))
        {
            return Missing;
        }

        if (!viewer.CanEdit(found))
        {
            return WorkItemError.Forbidden("Changing a shared report requires reports.share.");
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == found.Version ? found : Changed;
    }

    private async Task<IReadOnlyList<SavedReportDto>> ToDtosAsync(List<SavedReport> reports, ReportSharing.Viewer viewer, CancellationToken cancellationToken)
    {
        var people = await directory.GetPeopleAsync(reports.Select(r => r.OwnerId).ToHashSet(), cancellationToken);
        return
        [
            .. reports.Select(r => new SavedReportDto(
                r.Id, r.Name, r.Description, r.Definition, ReportSharingDto.Of(r),
                new PersonRefDto(r.OwnerId, people.TryGetValue(r.OwnerId, out var owner) ? owner.DisplayName : "Unknown person"),
                r.OwnerId == viewer.PersonId, viewer.CanEdit(r), r.UpdatedAt, EntityTag.Format(r.Version))),
        ];
    }

    [LoggerMessage(EventId = 4391, Level = LogLevel.Information, Message = "Saved report {ReportId} saved (shared: {IsShared})")]
    private static partial void LogSaved(ILogger logger, Guid reportId, bool isShared);

    [LoggerMessage(EventId = 4392, Level = LogLevel.Information, Message = "Saved report {ReportId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid reportId);
}
