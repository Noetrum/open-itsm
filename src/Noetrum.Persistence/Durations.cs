using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Noetrum.Persistence;

public static class Durations
{
    /// <summary>The UTC day of each moment. Moments are always saved in UTC, so on SQL Server their own date is that day.</summary>
    public static IQueryable<DateTime> SelectUtcDay(this IQueryable<DateTimeOffset> moments, DatabaseFacade database) =>
        database.IsSqlServer() ? moments.Select(m => m.Date) : moments.Select(m => m.UtcDateTime.Date);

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
