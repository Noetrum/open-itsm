using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Key">A state category, priority (as text) or core type key; may gain values.</param>
public sealed record ReportCount(string Key, int Count);

public sealed record ReportDay(DateOnly Date, int Created, int Resolved);

/// <summary>SLA results of one timer kind over a set of work items.</summary>
/// <param name="Timer"><c>Response</c> or <c>Resolution</c>; may gain values.</param>
/// <param name="MetInTime">Met within the target.</param>
/// <param name="Missed">Past the target, met late or not yet.</param>
/// <param name="InProgress">Not met yet, still within the target.</param>
/// <param name="Overdue">Past the target and not met yet (counted in <paramref name="Missed"/> too).</param>
/// <param name="AttainmentPercent">Met in time out of those decided (met in time or missed); null when none are.</param>
public sealed record ReportSla(string Timer, int MetInTime, int Missed, int InProgress, int Overdue, double? AttainmentPercent);

/// <summary>How requesters rated the way their items were handled.</summary>
/// <param name="Average">The mean score, 1 (very dissatisfied) to 5 (very satisfied); null without answers.</param>
/// <param name="Scores">Answers by score, every score from 1 to 5.</param>
public sealed record ReportSatisfaction(int Answers, double? Average, IReadOnlyList<ReportCount> Scores);

/// <param name="Group">The team the item was with when the time was logged; null for none.</param>
public sealed record ReportTeamTime(GroupRefDto? Group, long Minutes);

/// <param name="Key">A core type key; may gain values.</param>
public sealed record ReportTypeTime(string Key, long Minutes);

/// <summary>Time logged on work items, never by person.</summary>
/// <param name="ByTeam">The 20 teams with the most.</param>
public sealed record ReportTime(long TotalMinutes, IReadOnlyList<ReportTeamTime> ByTeam, IReadOnlyList<ReportTypeTime> ByCoreType);

/// <summary>Counts over the work items the caller may report on (their <c>reports.read</c> scope).</summary>
/// <param name="Open">Items not resolved or closed.</param>
/// <param name="OpenByState">Open items by state category (New, Open, Pending).</param>
/// <param name="Daily">Items created and resolved on each day of the window, in the caller's time zone, oldest first.</param>
/// <param name="MeanHoursToResolve">Average hours from creation to resolution of the items resolved in the window; null if none.</param>
/// <param name="OpenByAge">Open items by age since creation: <c>lt1d</c>, <c>1to3d</c>, <c>3to7d</c>, <c>7to30d</c>, <c>gt30d</c>.</param>
/// <param name="MeanOpenAgeHours">Average age in hours of the open items; null if none.</param>
/// <param name="Sla">SLA results of the items created in the window; null when there are too many to count.</param>
/// <param name="OpenSla">SLA state of the open items (how many are overdue); null when there are too many to count.</param>
/// <param name="Satisfaction">The ratings requesters gave, or last changed, in the window.</param>
/// <param name="Time">Time spent on the days of the window, on items of any age.</param>
public sealed record WorkItemReport(
    DateOnly From,
    DateOnly To,
    int Open,
    IReadOnlyList<ReportCount> OpenByState,
    IReadOnlyList<ReportCount> OpenByPriority,
    IReadOnlyList<ReportCount> OpenByCoreType,
    IReadOnlyList<ReportDay> Daily,
    int Resolved,
    double? MeanHoursToResolve,
    IReadOnlyList<ReportCount> OpenByAge,
    double? MeanOpenAgeHours,
    IReadOnlyList<ReportSla>? Sla,
    IReadOnlyList<ReportSla>? OpenSla,
    ReportSatisfaction Satisfaction,
    ReportTime Time);

/// <summary>
/// Dashboard figures. Only counts leave the database, never items, and only over the items within the caller's
/// <c>reports.read</c> scope (a team lead's groups, everything for a desk manager).
/// </summary>
public sealed partial class WorkItemReportService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    ISlaStatistics slaStatistics,
    IDirectory directory,
    TimeProvider timeProvider,
    ILogger<WorkItemReportService> logger)
{
    public const int MaxDays = 90;
    private const int MaxTeams = 20;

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

        // Whole days where the caller is, ending with today.
        var now = timeProvider.GetUtcNow();
        var today = LocalDays.DayOf(now, caller.TimeZone);
        var from = today.AddDays(1 - window);
        var start = LocalDays.StartOf(from, caller.TimeZone);

        var open = items.Where(w => w.StateCategory != StateCategory.Resolved && w.StateCategory != StateCategory.Closed);
        var byState = await open.GroupBy(w => w.StateCategory).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var byPriority = await open.GroupBy(w => w.Priority).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var byType = await open.GroupBy(w => w.CoreTypeKey).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);

        var created = await items.Where(w => w.CreatedAt >= start).Select(w => w.CreatedAt).CountByQuarterHourAsync(db.Database, cancellationToken);
        var resolvedInWindow = items.Where(w => w.ResolvedAt != null && w.ResolvedAt >= start);
        var resolved = await resolvedInWindow.Select(w => w.ResolvedAt!.Value).CountByQuarterHourAsync(db.Database, cancellationToken);
        var meanHours = await resolvedInWindow.AverageHoursAsync(db.Database, w => w.CreatedAt, w => w.ResolvedAt!.Value, cancellationToken);

        var ages = new List<ReportCount>(AgeBuckets.Length);
        foreach (var (key, newerThan, atLeast) in AgeBuckets)
        {
            var bucket = open;
            if (atLeast is { } least)
            {
                var newest = now - least;
                bucket = bucket.Where(w => w.CreatedAt <= newest);
            }

            if (newerThan is { } limit)
            {
                var oldest = now - limit;
                bucket = bucket.Where(w => w.CreatedAt > oldest);
            }

            ages.Add(new ReportCount(key, await bucket.CountAsync(cancellationToken)));
        }

        var meanAge = await open.AverageHoursAsync(db.Database, w => w.CreatedAt, _ => now, cancellationToken);
        var sla = await SlaAsync(items.Where(w => w.CreatedAt >= start), cancellationToken);
        var openSla = await SlaAsync(open, cancellationToken);

        var createdByDay = ByDay(created, caller.TimeZone);
        var resolvedByDay = ByDay(resolved, caller.TimeZone);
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
            meanHours is { } hours ? Math.Round(hours, 1) : null,
            ages,
            meanAge is { } age ? Math.Round(age, 1) : null,
            sla,
            openSla,
            await SatisfactionAsync(items, start, cancellationToken),
            await TimeAsync(items, from, today, cancellationToken));
        LogReport(logger, coreType ?? "(all)", window, report.Open);
        return report;
    }

    private async Task<ReportSatisfaction> SatisfactionAsync(IQueryable<WorkItem> items, DateTimeOffset start, CancellationToken cancellationToken)
    {
        var counts = await db.SurveyAnswers.AsNoTracking()
            .Where(a => a.AnsweredAt >= start && items.Any(w => w.Id == a.WorkItemId))
            .GroupBy(a => a.Score)
            .Select(g => new { Score = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Score, g => g.Count, cancellationToken);
        var answers = counts.Values.Sum();
        return new ReportSatisfaction(
            answers,
            answers == 0 ? null : Math.Round(counts.Sum(c => (double)c.Key * c.Value) / answers, 1),
            [
                .. Enumerable.Range(SurveyAnswer.MinScore, SurveyAnswer.MaxScore - SurveyAnswer.MinScore + 1)
                    .Select(s => new ReportCount(s.ToString(System.Globalization.CultureInfo.InvariantCulture), counts.GetValueOrDefault(s))),
            ]);
    }

    private async Task<ReportTime> TimeAsync(IQueryable<WorkItem> items, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var entries = db.TimeEntries.AsNoTracking()
            .Where(t => t.WorkedOn >= from && t.WorkedOn <= to)
            .Join(items, t => t.WorkItemId, w => w.Id, (t, w) => new { t.AssignmentGroupId, w.CoreTypeKey, Minutes = (long)t.Minutes });
        var byTeam = await entries.GroupBy(t => t.AssignmentGroupId)
            .Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) })
            .OrderByDescending(g => g.Minutes).ThenBy(g => g.Key)
            .Take(MaxTeams)
            .ToListAsync(cancellationToken);
        var byType = await entries.GroupBy(t => t.CoreTypeKey).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToListAsync(cancellationToken);
        var groups = await directory.GetGroupsAsync([.. byTeam.Where(t => t.Key is not null).Select(t => t.Key!.Value)], cancellationToken);
        return new ReportTime(
            byType.Sum(t => t.Minutes),
            [
                .. byTeam.Select(t => new ReportTeamTime(
                    t.Key is not { } id ? null : groups.TryGetValue(id, out var group) ? new GroupRefDto(id, group.Key, group.Name) : new GroupRefDto(id, "unknown", "Unknown group"),
                    t.Minutes)),
            ],
            [.. byType.OrderByDescending(t => t.Minutes).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => new ReportTypeTime(t.Key, t.Minutes))]);
    }

    private static Dictionary<DateOnly, int> ByDay(IEnumerable<MomentCount> counts, TimeZoneInfo zone) =>
        counts.GroupBy(c => LocalDays.DayOf(c.From, zone)).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));

    // Key, then the age range (newer than, at least): the first bucket has no lower age limit, the last no upper.
    // An item can even be from slightly later than now, when servers' clocks differ or a clock is set back.
    private static readonly (string Key, TimeSpan? NewerThan, TimeSpan? AtLeast)[] AgeBuckets =
    [
        ("lt1d", TimeSpan.FromDays(1), null),
        ("1to3d", TimeSpan.FromDays(3), TimeSpan.FromDays(1)),
        ("3to7d", TimeSpan.FromDays(7), TimeSpan.FromDays(3)),
        ("7to30d", TimeSpan.FromDays(30), TimeSpan.FromDays(7)),
        ("gt30d", null, TimeSpan.FromDays(30)),
    ];

    /// <summary>
    /// SLA counts of <paramref name="items"/> (already scoped to the caller). The timers live in the SLA module, so the
    /// ids cross over; above <see cref="ISlaStatistics.MaxItems"/> the figure is left out rather than estimated.
    /// </summary>
    private async Task<IReadOnlyList<ReportSla>?> SlaAsync(IQueryable<WorkItem> items, CancellationToken cancellationToken)
    {
        var ids = await items.Select(w => w.Id).Take(ISlaStatistics.MaxItems + 1).ToListAsync(cancellationToken);
        if (ids.Count > ISlaStatistics.MaxItems)
        {
            LogSlaSkipped(logger, ISlaStatistics.MaxItems);
            return null;
        }

        var counts = await slaStatistics.CountAsync(ids, cancellationToken);
        return [.. counts.Select(c => new ReportSla(c.Timer, c.MetInTime, c.Missed, c.InProgress, c.Overdue, Attainment(c)))];

        static double? Attainment(SlaTimerCounts c)
        {
            var decided = c.MetInTime + c.Missed;
            return decided == 0 ? null : Math.Round(100.0 * c.MetInTime / decided, 1);
        }
    }


    [LoggerMessage(EventId = 4310, Level = LogLevel.Debug, Message = "Work item report for {CoreType} over {Days} days: {Open} open")]
    private static partial void LogReport(ILogger logger, string coreType, int days, int open);

    [LoggerMessage(EventId = 4311, Level = LogLevel.Information, Message = "SLA figures left out of a report: more than {Max} work items")]
    private static partial void LogSlaSkipped(ILogger logger, int max);
}
