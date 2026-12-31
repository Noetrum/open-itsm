using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Noetrum.Persistence;

/// <param name="From">When the quarter of an hour starts.</param>
public sealed record MomentCount(DateTimeOffset From, int Count);

public static class Durations
{
    /// <summary>
    /// How many of the moments fall in each quarter of an hour that has any. Every time zone's days start on one, so these add up to
    /// days in any zone without the database knowing about zones. Moments are always saved in UTC, so on SQL Server their own parts are UTC.
    /// </summary>
    public static async Task<IReadOnlyList<MomentCount>> CountByQuarterHourAsync(this IQueryable<DateTimeOffset> moments, DatabaseFacade database, CancellationToken cancellationToken)
    {
        var parts = database.IsSqlServer()
            ? moments.Select(m => new { m.Year, m.Month, m.Day, m.Hour, Quarter = m.Minute / 15 })
            : moments.Select(m => new { m.UtcDateTime.Year, m.UtcDateTime.Month, m.UtcDateTime.Day, m.UtcDateTime.Hour, Quarter = m.UtcDateTime.Minute / 15 });
        var counts = await parts.GroupBy(p => p).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return [.. counts.Select(c => new MomentCount(new DateTimeOffset(c.Key.Year, c.Key.Month, c.Key.Day, c.Key.Hour, c.Key.Quarter * 15, 0, TimeSpan.Zero), c.Count))];
    }

    /// <summary>The mean time between two moments of each row, in hours; null without rows. SQL Server counts whole seconds.</summary>
    public static Task<double?> AverageHoursAsync<T>(
        this IQueryable<T> rows,
        DatabaseFacade database,
        Expression<Func<T, DateTimeOffset>> from,
        Expression<Func<T, DateTimeOffset>> to,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        Expression<Func<DateTimeOffset, DateTimeOffset, double?>> hours = database.IsSqlServer()
            ? (start, end) => EF.Functions.DateDiffSecond(start, end) / 3600.0
            : (start, end) => (end - start).TotalHours;

        var row = from.Parameters[0];
        var body = new Replace(hours.Parameters[0], from.Body).Visit(hours.Body);
        body = new Replace(hours.Parameters[1], new Replace(to.Parameters[0], row).Visit(to.Body)).Visit(body);
        return rows.Select(Expression.Lambda<Func<T, double?>>(body, row)).AverageAsync(cancellationToken);
    }
}
