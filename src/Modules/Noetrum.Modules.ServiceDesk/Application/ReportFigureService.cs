using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>One bar, point or row of a report.</summary>
/// <param name="Key">The field's value, or the first day of the period (<c>yyyy-MM-dd</c>); null for tickets without a value.</param>
/// <param name="IsOther">Everything that didn't get a bar of its own.</param>
/// <param name="Filter">The work item list's filter for the tickets counted here; null when there's none that matches them.</param>
public sealed record ReportCategory(string? Key, string Label, bool IsOther, string? Filter);

/// <param name="Values">One per category, in the same order; null where there's nothing to average.</param>
/// <param name="IsOther">Everything that didn't get a series of its own.</param>
public sealed record ReportSeries(string? Key, string Label, bool IsOther, IReadOnlyList<double?> Values);

/// <summary>A report's figures, over the tickets the caller may both report on and read.</summary>
/// <param name="From">The first day covered, where the caller is; null for any time. Whole weeks and months start earlier than the days asked for.</param>
/// <param name="Total">The figure over everything covered, in the measure's unit; null when there's nothing to average.</param>
/// <param name="LeftOut">How many values had too few tickets to be shown, for measures that have no "Other".</param>
public sealed record ReportFigures(DateOnly? From, DateOnly To, double? Total, IReadOnlyList<ReportCategory> Categories, IReadOnlyList<ReportSeries> Series, int LeftOut);

/// <summary>
/// Works out a report's figures. Only numbers leave the database. They cover tickets within the caller's
/// <c>reports.read</c> scope that they can also read: a report takes any filter, so counting tickets beyond that would
/// let its author find out what those say.
/// </summary>
public sealed partial class ReportFigureService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    ITypeSchemaService schemas,
    IDirectory directory,
    ICurrentCaller currentCaller,
    TimeProvider timeProvider,
    ILogger<ReportFigureService> logger)
{
    public const int MaxCategories = 20;
    public const int MaxSeries = 5;
    private const string Team = "assignmentGroupId";
    private const string Assignee = "assigneeId";

    /// <summary>What each measure can be broken down by. Only counts can be by person: the rest would rate individuals.</summary>
    public static IReadOnlyList<string> GroupFieldsFor(ReportMeasure measure) => measure switch
    {
        ReportMeasure.Tickets => WorkItemService.GroupFields,
        ReportMeasure.TimeSpent => [Team, "typeKey"],
        _ => [Team, "priority", "typeKey"],
    };

    /// <summary>Whether the figures of each group make up the total. Means don't.</summary>
    private static bool AddsUp(ReportMeasure measure) => measure is ReportMeasure.Tickets or ReportMeasure.TimeSpent;

    private sealed record Period(DateOnly? From, DateOnly To, DateTimeOffset? Start, TimeZoneInfo Zone);

    private sealed record Bucket(DateOnly First, DateOnly Next);

    /// <summary>What's wrong with the definition, by field; empty when nothing is.</summary>
    public Dictionary<string, string[]> Check(ReportDefinition report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!Enum.IsDefined(report.Measure) || !Enum.IsDefined(report.On) || !Enum.IsDefined(report.Form) || (report.Interval is { } given && !Enum.IsDefined(given)))
        {
            errors["definition"] = ["Choose a measure, date, interval and form this server knows."];
            return errors;
        }

        if (string.IsNullOrWhiteSpace(report.Filter))
        {
            errors["definition.filter"] = ["A JSON Logic filter is required; use true for everything."];
        }
        else if (!WorkItemFilter.TryParse(report.Filter, timeProvider.GetUtcNow(), out _, out var problem))
        {
            errors["definition.filter"] = [problem ?? "Invalid filter."];
        }
        else if (report.Measure != ReportMeasure.Tickets && Mentions(JsonNode.Parse(report.Filter), Assignee))
        {
            errors["definition.filter"] = ["Only the number of tickets can be for some assignees. Times and ratings of one person aren't reported."];
        }

        if (report.Days is < 1 or > ReportDefinition.MaxDays)
        {
            errors["definition.days"] = [$"Choose 1 to {ReportDefinition.MaxDays} days, or leave it out for any time."];
        }

        if (report.Interval is { } interval)
        {
            if (report.Days is not { } days)
            {
                errors["definition.days"] = ["Say how many days to show over time."];
            }
            else if (days / DaysIn(interval) > ReportDefinition.MaxIntervals)
            {
                errors["definition.interval"] = [$"That's too many to show. Choose a longer interval, or at most {ReportDefinition.MaxIntervals * DaysIn(interval)} days."];
            }

            if (report.GroupBy is not null)
            {
                errors["definition.groupBy"] = ["Show a field or a time interval, not both. Use splitBy for a series per value."];
            }
        }

        var fields = GroupFieldsFor(report.Measure);
        if (report.GroupBy is { } by && !fields.Contains(by, StringComparer.Ordinal))
        {
            errors["definition.groupBy"] = [$"This can be grouped by {string.Join(", ", fields)}."];
        }

        if (report.SplitBy is { } split)
        {
            if (report.Measure != ReportMeasure.Tickets || !fields.Contains(split, StringComparer.Ordinal) || split == report.GroupBy || (report.GroupBy is null && report.Interval is null))
            {
                errors["definition.splitBy"] = ["Only the number of tickets can be split, by another field than it's grouped by."];
            }
        }

        if (report.Form == ReportForm.Number ? report.GroupBy is not null || report.Interval is not null : report.GroupBy is null && report.Interval is null)
        {
            errors["definition.form"] = ["A single number has no groups or interval, and every other form needs one of them."];
        }
        else if (report.Form == ReportForm.Lines && report.Interval is null)
        {
            errors["definition.form"] = ["Lines are for figures over time."];
        }
        else if (report.Form == ReportForm.Columns && report.Interval is not null)
        {
            errors["definition.form"] = ["Columns are for figures by field. Use bars over time."];
        }
        else if (report.Form == ReportForm.Pie && (report.Interval is not null || report.SplitBy is not null || !AddsUp(report.Measure)))
        {
            errors["definition.form"] = ["A pie shows the parts of a whole: the number of tickets or the time spent, by one field."];
        }

        return errors;
    }

    public async Task<WorkItemResult<ReportFigures>> RunAsync(ReportDefinition report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (Check(report) is { Count: > 0 } errors)
        {
            return WorkItemError.Invalid(errors);
        }

        var caller = await currentCaller.GetAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var period = PeriodOf(report, LocalDays.DayOf(now, caller.TimeZone), caller.TimeZone);
        WorkItemFilter.TryParse(report.Filter, now, out var predicate, out _);
        var actor = await workItems.GetActorAsync(cancellationToken);
        var items = db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.ReportsRead))
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(predicate!);

        var figures = report.Measure switch
        {
            ReportMeasure.Tickets => await CountAsync(report, InPeriod(items, report.On, period), period, cancellationToken),
            ReportMeasure.HoursToResolve => await HoursAsync(report, InPeriod(items, ReportDate.Resolved, period), period, cancellationToken),
            ReportMeasure.TimeSpent => await TimeAsync(report, items, period, cancellationToken),
            _ => await RatingAsync(report, items, period, cancellationToken),
        };
        LogRun(logger, report.Measure, report.GroupBy, report.Interval, figures.Categories.Count);
        return figures;
    }

    private static int DaysIn(ReportInterval interval) => interval switch { ReportInterval.Day => 1, ReportInterval.Week => 7, _ => 30 };

    /// <summary>The days covered. Over time, the first week or month is a whole one, so it can be compared with the others.</summary>
    private static Period PeriodOf(ReportDefinition report, DateOnly today, TimeZoneInfo zone)
    {
        if (report.Days is not { } days)
        {
            return new Period(null, today, null, zone);
        }

        var from = today.AddDays(1 - days);
        from = report.Interval is { } interval ? StartOf(interval, from) : from;
        return new Period(from, today, LocalDays.StartOf(from, zone), zone);
    }

    internal static DateOnly StartOf(ReportInterval interval, DateOnly day) => interval switch
    {
        ReportInterval.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        ReportInterval.Month => new DateOnly(day.Year, day.Month, 1),
        _ => day,
    };

    private static List<Bucket> BucketsOf(ReportInterval interval, Period period)
    {
        var buckets = new List<Bucket>();
        for (var first = period.From!.Value; first <= period.To;)
        {
            var next = interval switch { ReportInterval.Day => first.AddDays(1), ReportInterval.Week => first.AddDays(7), _ => first.AddMonths(1) };
            buckets.Add(new Bucket(first, next));
            first = next;
        }

        return buckets;
    }

    private static List<ReportCategory> CategoriesOf(IEnumerable<Bucket> buckets) =>
        [.. buckets.Select(b => b.First.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Select(day => new ReportCategory(day, day, IsOther: false, Filter: null))];

    private static IQueryable<WorkItem> InPeriod(IQueryable<WorkItem> items, ReportDate on, Period period)
    {
        var start = period.Start;
        return (on, start) switch
        {
            (ReportDate.Created, null) => items,
            (ReportDate.Created, _) => items.Where(w => w.CreatedAt >= start),
            (_, null) => items.Where(w => w.ResolvedAt != null),
            _ => items.Where(w => w.ResolvedAt != null && w.ResolvedAt >= start),
        };
    }

    private async Task<ReportFigures> CountAsync(ReportDefinition report, IQueryable<WorkItem> items, Period period, CancellationToken cancellationToken)
    {
        var total = await items.CountAsync(cancellationToken);
        if (report.Interval is null && report.GroupBy is null)
        {
            return new ReportFigures(period.From, period.To, total, [], [], 0);
        }

        var split = report.SplitBy is { } by ? await TopAsync(items, by, MaxSeries, cancellationToken) : [];
        List<ReportCategory> categories;
        Func<IQueryable<WorkItem>, Task<int[]>> count;
        if (report.Interval is { } interval)
        {
            var buckets = BucketsOf(interval, period);
            categories = CategoriesOf(buckets);
            count = subset => CountByBucketAsync(subset, report.On, buckets, period.Zone, cancellationToken);
        }
        else
        {
            var field = report.GroupBy!;
            var shown = await TopAsync(items, field, MaxCategories, cancellationToken);
            var hasOther = shown.Sum(g => g.Count) < total;
            categories =
            [
                .. shown.Select(g => new ReportCategory(g.Value, g.Label, IsOther: false, DrillFilter(report, period, field, g.Value))),
                .. hasOther ? [new ReportCategory(null, "Other", IsOther: true, Filter: null)] : Array.Empty<ReportCategory>(),
            ];
            count = async subset =>
            {
                var groups = (await workItems.CountGroupsAsync(subset, field, cancellationToken)).ToDictionary(g => g.Value ?? string.Empty, g => g.Count, StringComparer.Ordinal);
                var counts = shown.Select(g => groups.GetValueOrDefault(g.Value ?? string.Empty)).ToList();
                return hasOther ? [.. counts, groups.Values.Sum() - counts.Sum()] : [.. counts];
            };
        }

        var all = await count(items);
        if (report.SplitBy is not { } splitField)
        {
            return new ReportFigures(period.From, period.To, total, categories, [Series(null, "Tickets", false, all)], 0);
        }

        var series = new List<ReportSeries>();
        var rest = (int[])all.Clone();
        foreach (var group in split)
        {
            var counts = await count(Having(items, splitField, group.Value));
            series.Add(Series(group.Value, group.Label, false, counts));
            for (var i = 0; i < rest.Length; i++)
            {
                // Something saved between two of the queries could make these differ by a ticket.
                rest[i] = Math.Max(0, rest[i] - counts[i]);
            }
        }

        if (split.Sum(g => g.Count) < total && rest.Any(c => c > 0))
        {
            series.Add(Series(null, "Other", true, rest));
        }

        return new ReportFigures(period.From, period.To, total, categories, series, 0);
    }

    private static ReportSeries Series(string? key, string label, bool isOther, IEnumerable<int> counts) => new(key, label, isOther, [.. counts.Select(c => (double?)c)]);

    /// <summary>The values with the most tickets, in reading order.</summary>
    private async Task<List<WorkItemService.GroupRow>> TopAsync(IQueryable<WorkItem> items, string field, int max, CancellationToken cancellationToken)
    {
        var rows = await workItems.CountGroupsAsync(items, field, cancellationToken);
        return [.. WorkItemService.InReadingOrder(rows.OrderByDescending(r => r.Count).ThenBy(r => r.Value, StringComparer.Ordinal).Take(max))];
    }

    private IQueryable<WorkItem> Having(IQueryable<WorkItem> items, string field, string? value)
    {
        if (!WorkItemFilter.TryParse(WorkItemService.FilterFor(field, value), timeProvider.GetUtcNow(), out var predicate, out var problem))
        {
            throw new InvalidOperationException($"No filter for {field}: {problem}");
        }

        return items.Where(predicate!);
    }

    private async Task<int[]> CountByBucketAsync(IQueryable<WorkItem> items, ReportDate on, List<Bucket> buckets, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var moments = on == ReportDate.Created ? items.Select(w => w.CreatedAt) : items.Select(w => w.ResolvedAt!.Value);
        var counts = new int[buckets.Count];
        foreach (var (from, count) in await moments.CountByQuarterHourAsync(db.Database, cancellationToken))
        {
            var day = LocalDays.DayOf(from, zone);
            var index = buckets.FindIndex(b => day >= b.First && day < b.Next);
            if (index >= 0)
            {
                counts[index] += count;
            }
        }

        return counts;
    }

    /// <summary>The list's filter for what a bar counts, or null when it would be too long.</summary>
    private static string? DrillFilter(ReportDefinition report, Period period, string field, string? value)
    {
        var conditions = new JsonArray(JsonNode.Parse(WorkItemService.FilterFor(field, value)));
        if (report.Filter.Trim() != "true")
        {
            conditions.Add(JsonNode.Parse(report.Filter));
        }

        var date = report.On == ReportDate.Created ? "createdAt" : "resolvedAt";
        if (period.Start is { } start)
        {
            conditions.Add(new JsonObject { [">="] = new JsonArray(new JsonObject { ["var"] = date }, start.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)) });
        }
        else if (report.On == ReportDate.Resolved)
        {
            conditions.Add(new JsonObject { ["!="] = new JsonArray(new JsonObject { ["var"] = date }, null) });
        }

        var filter = (conditions.Count == 1 ? conditions[0]! : new JsonObject { ["and"] = conditions }).ToJsonString();
        return filter.Length <= WorkItemFilter.MaxLength ? filter : null;
    }

    private async Task<ReportFigures> HoursAsync(ReportDefinition report, IQueryable<WorkItem> items, Period period, CancellationToken cancellationToken)
    {
        Task<double?> Mean(IQueryable<WorkItem> of) => of.AverageHoursAsync(db.Database, w => w.CreatedAt, w => w.ResolvedAt!.Value, cancellationToken);
        var total = await Mean(items);
        if (report.Interval is { } interval)
        {
            var buckets = BucketsOf(interval, period);
            var values = new List<double?>();
            foreach (var bucket in buckets)
            {
                var (start, end) = (LocalDays.StartOf(bucket.First, period.Zone), LocalDays.StartOf(bucket.Next, period.Zone));
                values.Add(await Mean(items.Where(w => w.ResolvedAt >= start && w.ResolvedAt < end)));
            }

            return Figures(period, total, CategoriesOf(buckets), "Hours to resolve", values, 0);
        }

        return await ByFieldAsync(report, items, period, total, "Hours to resolve", Mean, cancellationToken);
    }

    private async Task<ReportFigures> RatingAsync(ReportDefinition report, IQueryable<WorkItem> items, Period period, CancellationToken cancellationToken)
    {
        var start = period.Start;
        var answers = db.SurveyAnswers.AsNoTracking().Where(a => start == null || a.AnsweredAt >= start);
        Task<double?> Mean(IQueryable<WorkItem> of) => answers.Where(a => of.Any(w => w.Id == a.WorkItemId)).AverageAsync(a => (double?)a.Score, cancellationToken);
        var total = await Mean(items);
        if (report.Interval is { } interval)
        {
            var buckets = BucketsOf(interval, period);
            var (sums, counts) = (new double[buckets.Count], new int[buckets.Count]);
            for (var score = SurveyAnswer.MinScore; score <= SurveyAnswer.MaxScore; score++)
            {
                var given = score;
                var moments = answers.Where(a => a.Score == given && items.Any(w => w.Id == a.WorkItemId)).Select(a => a.AnsweredAt);
                foreach (var (from, count) in await moments.CountByQuarterHourAsync(db.Database, cancellationToken))
                {
                    var day = LocalDays.DayOf(from, period.Zone);
                    if (buckets.FindIndex(b => day >= b.First && day < b.Next) is >= 0 and var index)
                    {
                        sums[index] += (double)score * count;
                        counts[index] += count;
                    }
                }
            }

            return Figures(period, total, CategoriesOf(buckets), "Rating", [.. sums.Zip(counts, (sum, count) => count == 0 ? (double?)null : sum / count)], 0);
        }

        return await ByFieldAsync(report, items.Where(w => answers.Any(a => a.WorkItemId == w.Id)), period, total, "Rating", Mean, cancellationToken);
    }

    /// <summary>A mean for each of the values with the most tickets. There's no "Other": a mean over the rest says little.</summary>
    private async Task<ReportFigures> ByFieldAsync(
        ReportDefinition report, IQueryable<WorkItem> items, Period period, double? total, string label, Func<IQueryable<WorkItem>, Task<double?>> mean, CancellationToken cancellationToken)
    {
        if (report.GroupBy is not { } field)
        {
            return new ReportFigures(period.From, period.To, Round(total), [], [], 0);
        }

        var groups = await workItems.CountGroupsAsync(items, field, cancellationToken);
        var shown = WorkItemService.InReadingOrder(groups.OrderByDescending(g => g.Count).ThenBy(g => g.Value, StringComparer.Ordinal).Take(MaxCategories)).ToList();
        var values = new List<double?>();
        foreach (var group in shown)
        {
            values.Add(await mean(Having(items, field, group.Value)));
        }

        return Figures(period, total, [.. shown.Select(g => new ReportCategory(g.Value, g.Label, IsOther: false, Filter: null))], label, values, groups.Count - shown.Count);
    }

    /// <summary>By team, time counts for the team the ticket was with when it was logged.</summary>
    private async Task<ReportFigures> TimeAsync(ReportDefinition report, IQueryable<WorkItem> items, Period period, CancellationToken cancellationToken)
    {
        const string label = "Time spent";
        var (from, to) = (period.From, period.To);
        var entries = db.TimeEntries.AsNoTracking()
            .Where(t => (from == null || t.WorkedOn >= from) && t.WorkedOn <= to)
            .Join(items, t => t.WorkItemId, w => w.Id, (t, w) => new { t.WorkedOn, t.AssignmentGroupId, w.TypeKey, Minutes = (long)t.Minutes });
        var total = await entries.SumAsync(t => t.Minutes, cancellationToken);
        if (report.Interval is { } interval)
        {
            var byDay = await entries.GroupBy(t => t.WorkedOn).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToListAsync(cancellationToken);
            var buckets = BucketsOf(interval, period);
            return Figures(period, total, CategoriesOf(buckets), label, [.. buckets.Select(b => (double?)byDay.Where(d => d.Key >= b.First && d.Key < b.Next).Sum(d => d.Minutes))], 0);
        }

        if (report.GroupBy is null)
        {
            return new ReportFigures(period.From, period.To, total, [], [], 0);
        }

        List<(string? Key, string Label, long Minutes)> rows;
        if (report.GroupBy == Team)
        {
            var sums = await entries.GroupBy(t => t.AssignmentGroupId).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToListAsync(cancellationToken);
            var teams = await directory.GetGroupsAsync(sums.Select(s => s.Key).OfType<Guid>().ToHashSet(), cancellationToken);
            rows = [.. sums.Select(s => (s.Key?.ToString(), s.Key is not { } id ? "No group" : teams.TryGetValue(id, out var team) ? team.Name : "Unknown group", s.Minutes))];
        }
        else
        {
            var sums = await entries.GroupBy(t => t.TypeKey).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToListAsync(cancellationToken);
            rows = [];
            foreach (var sum in sums)
            {
                rows.Add((sum.Key, (await schemas.GetTypeAsync(sum.Key, cancellationToken))?.Name ?? sum.Key, sum.Minutes));
            }
        }

        var shown = rows.OrderByDescending(r => r.Minutes).ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase).Take(MaxCategories).ToList();
        var rest = total - shown.Sum(r => r.Minutes);
        var categories = shown.Select(r => new ReportCategory(r.Key, r.Label, IsOther: false, Filter: null)).ToList();
        var values = shown.Select(r => (double?)r.Minutes).ToList();
        if (rest > 0)
        {
            categories.Add(new ReportCategory(null, "Other", IsOther: true, Filter: null));
            values.Add(rest);
        }

        return Figures(period, total, categories, label, values, 0);
    }

    private static ReportFigures Figures(Period period, double? total, List<ReportCategory> categories, string label, List<double?> values, int leftOut) =>
        new(period.From, period.To, Round(total), categories, [new ReportSeries(null, label, IsOther: false, [.. values.Select(Round)])], leftOut);

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 2) : null;

    /// <summary>Whether the filter reads this field anywhere.</summary>
    private static bool Mentions(JsonNode? node, string field) => node switch
    {
        JsonObject o => o.Any(p => (p.Key == "var" && Names(p.Value, field)) || Mentions(p.Value, field)),
        JsonArray a => a.Any(n => Mentions(n, field)),
        _ => false,
    };

    private static bool Names(JsonNode? variable, string field) =>
        (variable is JsonArray { Count: > 0 } a ? a[0] : variable) is JsonValue v && v.TryGetValue<string>(out var name) && name == field;

    [LoggerMessage(EventId = 4390, Level = LogLevel.Debug, Message = "Report on {Measure} by {Field} or {Interval}: {Count} categories")]
    private static partial void LogRun(ILogger logger, ReportMeasure measure, string? field, ReportInterval? interval, int count);
}
