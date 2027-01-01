using Noetrum.Expressions;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>What a recurrence counts in. May gain values.</summary>
public enum RecurrenceUnit
{
    Day = 0,
    Week = 1,
    Month = 2,
}

/// <summary>When something happens again: on which days, and at what time by the clocks of a time zone.</summary>
public sealed record Recurrence
{
    public const int MaxEvery = 99;

    /// <summary><see cref="WeekOfMonth"/> for the last one of the month.</summary>
    public const int LastWeek = -1;

    public static readonly DateOnly EarliestDay = new(2000, 1, 1);
    public static readonly DateOnly LatestDay = new(2100, 12, 31);

    public RecurrenceUnit Unit { get; init; }

    /// <summary>Every this many days, weeks or months, counted from <see cref="StartsOn"/>.</summary>
    public int Every { get; init; } = 1;

    /// <summary>Weekly: the days of the week. Monthly with <see cref="WeekOfMonth"/>: the one day.</summary>
    public IReadOnlyList<DayOfWeek> Weekdays { get; init; } = [];

    /// <summary>Monthly: 1 to 31. In a shorter month, its last day.</summary>
    public int? DayOfMonth { get; init; }

    /// <summary>Monthly: the first to fourth such weekday, or the last one (-1).</summary>
    public int? WeekOfMonth { get; init; }

    public TimeOnly Time { get; init; }

    public string TimeZone { get; init; } = "UTC";

    public DateOnly StartsOn { get; init; }

    /// <summary>The last day it can happen on.</summary>
    public DateOnly? EndsOn { get; init; }

    /// <summary>The first time after this moment, or null when it's over.</summary>
    public DateTimeOffset? Next(DateTimeOffset after)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        var today = LocalDays.DayOf(after, zone);

        // From the day before: clocks that change can move a time past midnight.
        foreach (var day in DaysFrom(today > StartsOn ? today.AddDays(-1) : StartsOn))
        {
            if (day > (EndsOn ?? LatestDay))
            {
                return null;
            }

            if (LocalDays.At(day, Time, zone) is var moment && moment > after)
            {
                return moment;
            }
        }

        return null;
    }

    /// <summary>Its days in order, from the first on or after this one. Ends a little after <see cref="LatestDay"/>.</summary>
    private IEnumerable<DateOnly> DaysFrom(DateOnly from)
    {
        from = from < StartsOn ? StartsOn : from;
        for (var turn = Math.Max(0, TurnsBefore(from)); ; turn++)
        {
            var any = false;
            foreach (var day in DaysOfTurn(turn))
            {
                any = true;
                if (day >= from)
                {
                    yield return day;
                }

                if (day > LatestDay)
                {
                    yield break;
                }
            }

            if (!any)
            {
                yield break;
            }
        }
    }

    private int TurnsBefore(DateOnly day) => Unit switch
    {
        RecurrenceUnit.Day => (day.DayNumber - StartsOn.DayNumber) / Every,
        RecurrenceUnit.Week => (day.DayNumber - Monday(StartsOn).DayNumber) / (7 * Every),
        _ => (((day.Year - StartsOn.Year) * 12) + day.Month - StartsOn.Month) / Every,
    };

    private IEnumerable<DateOnly> DaysOfTurn(int turn)
    {
        switch (Unit)
        {
            case RecurrenceUnit.Day:
                return [StartsOn.AddDays(turn * Every)];
            case RecurrenceUnit.Week:
                var monday = Monday(StartsOn).AddDays(turn * 7 * Every);
                return Weekdays.Select(d => monday.AddDays(FromMonday(d))).Order();
            default:
                var first = new DateOnly(StartsOn.Year, StartsOn.Month, 1).AddMonths(turn * Every);
                return [WeekOfMonth is { } week && Weekdays is [var weekday] ? WeekdayOfMonth(first, week, weekday) : first.AddDays(Math.Min(DayOfMonth ?? 1, DaysInMonth(first)) - 1)];
        }
    }

    private static DateOnly WeekdayOfMonth(DateOnly first, int week, DayOfWeek weekday)
    {
        if (week == LastWeek)
        {
            var last = first.AddDays(DaysInMonth(first) - 1);
            return last.AddDays(-((last.DayOfWeek - weekday + 7) % 7));
        }

        return first.AddDays(((weekday - first.DayOfWeek + 7) % 7) + (7 * (week - 1)));
    }

    private static int DaysInMonth(DateOnly day) => DateTime.DaysInMonth(day.Year, day.Month);

    private static DateOnly Monday(DateOnly day) => day.AddDays(-FromMonday(day.DayOfWeek));

    private static int FromMonday(DayOfWeek day) => ((int)day + 6) % 7;
}
