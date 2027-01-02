using Noetrum.Authorization;
using Noetrum.Host.ConfigurationPackages;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Host.ReportFiles;

/// <summary>
/// Exports the saved reports and dashboards the caller can see, and imports them as the caller's own. It lives in the host
/// to share how configuration packages name groups and people. Everything is saved through the reports' own services, so an
/// import can do nothing their endpoints wouldn't allow.
/// </summary>
internal sealed partial class ReportFileService(
    SavedReportService reports,
    DashboardService dashboards,
    ReportSharing sharing,
    PackageReferences references,
    ICurrentCaller currentCaller,
    ServiceDeskDbContext db,
    ILogger<ReportFileService> logger)
{
    /// <summary>As many as one person can see at most: their own and every shared one.</summary>
    public const int MaxReports = SavedReport.MaxPerOwner + SavedReport.MaxShared;
    public const int MaxDashboards = Dashboard.MaxPerOwner + SavedReport.MaxShared;

    private const string ReportKind = "report";
    private const string DashboardKind = "dashboard";

    private static readonly ReportSharingDto OnlyMe = new(ReportAudience.Private, []);

    public async Task<ReportFile> ExportAsync(ReportExportLevel level, CancellationToken cancellationToken)
    {
        var keys = new Dictionary<Guid, string>();
        var exportedReports = new List<ReportFileReport>();
        foreach (var report in (await reports.ListAsync(cancellationToken)).Where(r => Includes(level, r.Sharing)))
        {
            var key = $"{ReportKind}-{keys.Count + 1}";
            keys[report.Id] = key;
            exportedReports.Add(new ReportFileReport(key, report.Name, report.Description, await NameInAsync(report.Definition, cancellationToken), report.Sharing));
        }

        var exportedDashboards = (await dashboards.ListAsync(cancellationToken))
            .Where(d => Includes(level, d.Sharing))
            .Select((d, i) =>
            {
                var tiles = d.Tiles.Where(t => keys.ContainsKey(t.ReportId)).Select(t => new ReportFileTile(keys[t.ReportId], t.IsWide)).ToList();
                return new ReportFileDashboard($"{DashboardKind}-{i + 1}", d.Name, d.Description, tiles, d.Sharing, d.Tiles.Count - tiles.Count);
            })
            .ToList();
        LogExported(logger, level, exportedReports.Count, exportedDashboards.Count);
        return new ReportFile(ReportFile.CurrentFormatVersion, exportedReports, exportedDashboards);
    }

    /// <summary>
    /// Adds the file's reports and dashboards, all of them or none. What the caller already has just the same is skipped, and
    /// nothing is ever overwritten. A dry run does the same and rolls it back.
    /// </summary>
    public async Task<WorkItemResult<ReportImportResult>> ImportAsync(ReportFile file, bool dryRun, ReportImportSharing share, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (CheckShape(file) is { } malformed)
        {
            return malformed;
        }

        var viewer = await sharing.GetViewerAsync(cancellationToken);
        if (viewer.PersonId is null)
        {
            return WorkItemError.Forbidden("Saved reports belong to a person; this caller has no person record.");
        }

        if (share == ReportImportSharing.AsFile && !viewer.CanShare)
        {
            return WorkItemError.Forbidden("Sharing reports and dashboards requires reports.share. Import them as private instead.");
        }

        var knownRoles = share == ReportImportSharing.AsFile
            ? (await sharing.ListRolesAsync(cancellationToken)).Select(r => r.Key).ToHashSet(StringComparer.Ordinal)
            : [];
        var items = new List<ReportImportItem>();
        await using var transaction = await SharedTransaction.BeginAsync([db], cancellationToken);

        var ids = await ImportReportsAsync(file.Reports ?? [], share, knownRoles, transaction, items, cancellationToken);
        await ImportDashboardsAsync(file.Dashboards ?? [], ids, share, knownRoles, transaction, items, cancellationToken);

        var created = items.Count(i => i.Outcome == PackageOutcome.Created);
        var refused = items.Count(i => i.Outcome is PackageOutcome.Conflict or PackageOutcome.Invalid);
        var applied = !dryRun && refused == 0;
        if (applied)
        {
            await transaction.CommitAsync(cancellationToken);
            LogImported(logger, created, share);
        }
        else
        {
            LogNotApplied(logger, dryRun, created, refused);
        }

        return new ReportImportResult(applied, dryRun, items);
    }

    private static bool Includes(ReportExportLevel level, ReportSharingDto shared) => level switch
    {
        ReportExportLevel.All => true,
        ReportExportLevel.Roles => shared.Audience is ReportAudience.Everyone or ReportAudience.Roles,
        _ => shared.Audience == ReportAudience.Everyone,
    };

    private static WorkItemError? CheckShape(ReportFile file)
    {
        if (file.FormatVersion != ReportFile.CurrentFormatVersion)
        {
            return WorkItemError.Invalid("formatVersion", $"This server reads version {ReportFile.CurrentFormatVersion} of the file.");
        }

        var reports = file.Reports ?? [];
        var dashboards = file.Dashboards ?? [];
        if (reports.Count > MaxReports || reports.Any(r => r is null || string.IsNullOrWhiteSpace(r.Key)) || reports.DistinctBy(r => r.Key).Count() != reports.Count)
        {
            return WorkItemError.Invalid("reports", $"At most {MaxReports} reports, each with a key of its own.");
        }

        if (dashboards.Count > MaxDashboards || dashboards.Any(d => d is null || string.IsNullOrWhiteSpace(d.Key)) || dashboards.DistinctBy(d => d.Key).Count() != dashboards.Count)
        {
            return WorkItemError.Invalid("dashboards", $"At most {MaxDashboards} dashboards, each with a key of its own.");
        }

        var keys = reports.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        return dashboards.Any(d => d.Tiles?.Any(t => t?.Report is null || !keys.Contains(t.Report)) == true)
            ? WorkItemError.Invalid("dashboards", "A dashboard shows a report that isn't in the file.")
            : null;
    }

    /// <summary>The ids the file's reports have here. Those that were refused have none.</summary>
    private async Task<Dictionary<string, Guid>> ImportReportsAsync(
        IReadOnlyList<ReportFileReport> entries,
        ReportImportSharing share,
        HashSet<string> knownRoles,
        SharedTransaction transaction,
        List<ReportImportItem> items,
        CancellationToken cancellationToken)
    {
        var mine = (await reports.ListAsync(cancellationToken)).Where(r => r.IsMine).ToList();
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var given in entries)
        {
            // A missing name is refused below, with the other checks.
            var entry = given with { Name = given.Name ?? string.Empty };
            var (definition, problems, notes) = await FindInAsync(entry.Definition, cancellationToken);
            if (problems.Count > 0)
            {
                items.Add(new ReportImportItem(ReportKind, entry.Key, entry.Name, PackageOutcome.Invalid, OnlyMe, problems));
                continue;
            }

            if (mine.Find(r => IsSame(r, entry, definition)) is { } existing)
            {
                ids[entry.Key] = existing.Id;
                items.Add(new ReportImportItem(ReportKind, entry.Key, entry.Name, PackageOutcome.Unchanged, existing.Sharing, []));
                continue;
            }

            var shared = SharingFor(entry.Sharing, share, knownRoles, notes);
            var result = await reports.CreateAsync(new SaveReportRequest(entry.Name, definition, entry.Description, shared), cancellationToken);

            // A row that was refused would be saved with the next entry.
            transaction.ClearTracked();
            if (result.Value is { } created)
            {
                ids[entry.Key] = created.Id;
                mine.Add(created);
            }

            items.Add(ItemFor(ReportKind, entry.Key, entry.Name, shared, result.Error, notes));
        }

        return ids;
    }

    private async Task ImportDashboardsAsync(
        IReadOnlyList<ReportFileDashboard> entries,
        Dictionary<string, Guid> ids,
        ReportImportSharing share,
        HashSet<string> knownRoles,
        SharedTransaction transaction,
        List<ReportImportItem> items,
        CancellationToken cancellationToken)
    {
        var mine = (await dashboards.ListAsync(cancellationToken)).Where(d => d.IsMine).ToList();
        foreach (var packaged in entries)
        {
            var entry = packaged with { Name = packaged.Name ?? string.Empty };
            var given = entry.Tiles ?? [];

            // Two reports in the file can be the same one here; a dashboard shows each once.
            var tiles = given.Where(t => ids.ContainsKey(t.Report)).Select(t => new DashboardTile(ids[t.Report], t.IsWide)).DistinctBy(t => t.ReportId).ToList();
            var notes = new List<string>();
            if (entry.MissingReports > 0)
            {
                notes.Add($"Reports it showed that aren't in the file: {entry.MissingReports}.");
            }

            if (given.Count(t => !ids.ContainsKey(t.Report)) is > 0 and var refused)
            {
                notes.Add($"Reports it shows that can't be imported: {refused}.");
            }

            if (mine.Find(d => IsSame(d, entry, tiles)) is { } existing)
            {
                items.Add(new ReportImportItem(DashboardKind, entry.Key, entry.Name, PackageOutcome.Unchanged, existing.Sharing, notes));
                continue;
            }

            var shared = SharingFor(entry.Sharing, share, knownRoles, notes);
            var result = await dashboards.CreateAsync(new SaveDashboardRequest(entry.Name, tiles, entry.Description, shared), cancellationToken);
            transaction.ClearTracked();
            if (result.Value is { } created)
            {
                mine.Add(created);
            }

            items.Add(ItemFor(DashboardKind, entry.Key, entry.Name, shared, result.Error, notes));
        }
    }

    private static ReportImportItem ItemFor(string kind, string key, string name, ReportSharingDto shared, WorkItemError? error, List<string> notes)
    {
        var outcome = error switch
        {
            null => PackageOutcome.Created,
            { Kind: WorkItemErrorKind.Conflict } => PackageOutcome.Conflict,
            _ => PackageOutcome.Invalid,
        };
        return new ReportImportItem(kind, key, name, outcome, shared, error is null ? notes : [.. error.Errors.Values.SelectMany(m => m), .. notes]);
    }

    /// <summary>Whom to share an entry with. Roles that don't exist here are left out; with none left it's private, never for everyone.</summary>
    private static ReportSharingDto SharingFor(ReportSharingDto? given, ReportImportSharing share, HashSet<string> knownRoles, List<string> notes)
    {
        if (share == ReportImportSharing.Private || given is null)
        {
            return OnlyMe;
        }

        if (given.Audience != ReportAudience.Roles)
        {
            return new ReportSharingDto(given.Audience, []);
        }

        var roles = (given.Roles ?? []).Where(r => r is not null).Distinct(StringComparer.Ordinal).ToList();
        var unknown = roles.Where(r => !knownRoles.Contains(r)).ToList();
        if (unknown.Count > 0)
        {
            notes.Add($"Roles that don't exist here, left out: {string.Join(", ", unknown)}.");
        }

        var known = roles.Except(unknown, StringComparer.Ordinal).ToList();
        return known.Count > 0 ? new ReportSharingDto(ReportAudience.Roles, known) : OnlyMe;
    }

    private static bool IsSame(SavedReportDto mine, ReportFileReport entry, ReportDefinition? definition) =>
        definition is not null
        && HasSameText(mine.Name, mine.Description, entry.Name, entry.Description)
        && mine.Definition with { Filter = string.Empty } == definition with { Filter = string.Empty }
        && ReportFilters.AreSame(mine.Definition.Filter, definition.Filter);

    private static bool IsSame(DashboardDto mine, ReportFileDashboard entry, List<DashboardTile> tiles) =>
        HasSameText(mine.Name, mine.Description, entry.Name, entry.Description)
        && mine.Tiles.Select(t => new DashboardTile(t.ReportId, t.IsWide)).SequenceEqual(tiles);

    private static bool HasSameText(string name, string? description, string? otherName, string? otherDescription) =>
        name == otherName?.Trim() && (description ?? string.Empty) == (otherDescription?.Trim() ?? string.Empty);

    private async Task<ReportDefinition> NameInAsync(ReportDefinition definition, CancellationToken cancellationToken) =>
        ReportFilters.Parse(definition.Filter) is { } filter
            ? definition with { Filter = (await references.NameInAsync(filter, cancellationToken))!.ToJsonString() }
            : definition;

    /// <summary>The definition with names replaced by this environment's ids, what stops it, and what to look at afterwards.</summary>
    private async Task<(ReportDefinition? Definition, List<string> Problems, List<string> Notes)> FindInAsync(ReportDefinition? definition, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        if (definition is null || ReportFilters.Parse(definition.Filter) is not { } filter)
        {
            return (definition, problems, notes);
        }

        // As in the people API, only holders of people.manage may find out who has an email address.
        if (ReportFilters.NamesPeople(filter) && !(await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.PeopleManage))
        {
            problems.Add("Its conditions name people by email address; importing them needs people.manage.");
            return (definition, problems, notes);
        }

        if (ReportFilters.HasIds(filter))
        {
            notes.Add("Its conditions refer to people or teams by id. If the file is from another environment, choose them again.");
        }

        var found = await references.FindInAsync(filter, "Conditions", problems, cancellationToken);
        return (definition with { Filter = found!.ToJsonString() }, problems, notes);
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Exported reports at level {Level}: {Reports} reports, {Dashboards} dashboards")]
    private static partial void LogExported(ILogger logger, ReportExportLevel level, int reports, int dashboards);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Imported {Created} reports and dashboards (sharing: {Sharing})")]
    private static partial void LogImported(ILogger logger, int created, ReportImportSharing sharing);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "Report file not applied (dry run {DryRun}): {Created} to add, {Refused} refused")]
    private static partial void LogNotApplied(ILogger logger, bool dryRun, int created, int refused);
}
