using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Key">A state category, priority (as text) or core type key; may gain values.</param>
public sealed record ReportCount(string Key, int Count);

public sealed record ReportDay(DateOnly Date, int Created, int Resolved);

/// <summary>Counts over the work items the caller may report on (their <c>reports.read</c> scope).</summary>
/// <param name="Open">Items not resolved or closed.</param>
/// <param name="OpenByState">Open items by state category (New, Open, Pending).</param>
/// <param name="Daily">Items created and resolved on each UTC day of the window, oldest first.</param>
/// <param name="MeanHoursToResolve">Average hours from creation to resolution of the items resolved in the window; null if none.</param>
public sealed record WorkItemReport(
    DateOnly From,
    DateOnly To,
    int Open,
    IReadOnlyList<ReportCount> OpenByState,
    IReadOnlyList<ReportCount> OpenByPriority,
    IReadOnlyList<ReportCount> OpenByCoreType,
    IReadOnlyList<ReportDay> Daily,
    int Resolved,
    double? MeanHoursToResolve);

/// <summary>
/// Dashboard figures. Only counts leave the database, never items, and only over the items within the caller's
/// <c>reports.read</c> scope (a team lead's groups, everything for a desk manager).
/// </summary>
public sealed partial class WorkItemReportService(
    ServiceDeskDbContext db, ICurrentCaller currentCaller, ICurrentPerson currentPerson, TimeProvider timeProvider, ILogger<WorkItemReportService> logger)
{
    public const int MaxDays = 90;

    public async Task<WorkItemResult<WorkItemReport>> SummaryAsync(string? coreType, int? days, CancellationToken cancellationToken)
    {
        var window = days ?? 30;
        if (window is < 1 or > MaxDays)
        {
            return WorkItemError.Invalid("days", $"Days must be between 1 and {MaxDays}.");
        }

        var caller = await currentCaller.GetAsync(cancellationToken);
        var person = await currentPerson.GetAsync(cancellationToken);
        var actor = person is null ? Actor.Nobody with { Permissions = caller.Permissions } : new Actor(person.Id, person.GroupIds, caller.Permissions);

        var items = db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.ReportsRead));
        if (!string.IsNullOrWhiteSpace(coreType))
        {
            items = items.Where(w => w.CoreTypeKey == coreType);
        }

        // Whole UTC days, ending with today.
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var from = today.AddDays(1 - window);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        var open = items.Where(w => w.StateCategory != StateCategory.Resolved && w.StateCategory != StateCategory.Closed);
        var byState = await open.GroupBy(w => w.StateCategory).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var byPriority = await open.GroupBy(w => w.Priority).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var byType = await open.GroupBy(w => w.CoreTypeKey).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);

        // Grouped by UTC calendar day; the key is read back as numbers because a date-typed key doesn't materialize.
        var created = await items.Where(w => w.CreatedAt >= start).Select(w => w.CreatedAt)
            .GroupBy(at => at.UtcDateTime.Date).Select(g => new DayCount(g.Key.Year, g.Key.Month, g.Key.Day, g.Count())).ToListAsync(cancellationToken);
        var resolvedInWindow = items.Where(w => w.ResolvedAt != null && w.ResolvedAt >= start);
        var resolved = await resolvedInWindow.Select(w => w.ResolvedAt!.Value)
            .GroupBy(at => at.UtcDateTime.Date).Select(g => new DayCount(g.Key.Year, g.Key.Month, g.Key.Day, g.Count())).ToListAsync(cancellationToken);
        var meanHours = await resolvedInWindow.Select(w => (double?)(w.ResolvedAt!.Value - w.CreatedAt).TotalHours).AverageAsync(cancellationToken);

        var createdByDay = created.ToDictionary(c => new DateOnly(c.Year, c.Month, c.Day), c => c.Count);
        var resolvedByDay = resolved.ToDictionary(c => new DateOnly(c.Year, c.Month, c.Day), c => c.Count);
        var daily = Enumerable.Range(0, window)
            .Select(i => from.AddDays(i))
            .Select(d => new ReportDay(d, createdByDay.GetValueOrDefault(d), resolvedByDay.GetValueOrDefault(d)))
            .ToList();

        var report = new WorkItemReport(
            from,
            today,
            byState.Sum(s => s.Count),
            [.. byState.OrderBy(s => s.Key).Select(s => new ReportCount(s.Key.ToString(), s.Count))],
            [.. byPriority.OrderBy(p => p.Key).Select(p => new ReportCount(p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Count))],
            [.. byType.OrderByDescending(t => t.Count).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => new ReportCount(t.Key, t.Count))],
            daily,
            resolved.Sum(r => r.Count),
            meanHours is { } hours ? Math.Round(hours, 1) : null);
        LogReport(logger, coreType ?? "(all)", window, report.Open);
        return report;
    }

    private sealed record DayCount(int Year, int Month, int Day, int Count);

    [LoggerMessage(EventId = 4310, Level = LogLevel.Debug, Message = "Work item report for {CoreType} over {Days} days: {Open} open")]
    private static partial void LogReport(ILogger logger, string coreType, int days, int open);
}
