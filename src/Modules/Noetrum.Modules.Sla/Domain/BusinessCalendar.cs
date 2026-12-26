namespace Noetrum.Modules.Sla.Domain;

/// <summary>Working hours on one weekday, in minutes from local midnight. <see cref="EndMinute"/> may be 1440 (the end of the day).</summary>
public readonly record struct WorkingInterval(DayOfWeek Day, int StartMinute, int EndMinute);

/// <summary>
/// Business-time arithmetic over a calendar: weekly working hours in an IANA time zone, minus holidays, or every
/// minute of every day. Pure and deterministic, so SLA timers can be replayed from their events at any time.
/// </summary>
/// <remarks>
/// <para>Hours are wall-clock times in the calendar's zone, so a day's window follows daylight saving time: a
/// 00:00-24:00 day lasts 23 hours when clocks go forward and 25 when they go back. A bound that falls in the hour
/// skipped when clocks go forward moves to the moment they change; a bound in the hour repeated when they go
/// back means its first occurrence.</para>
/// <para>Holidays are whole local days. Intervals can't cross midnight; an overnight shift is two intervals.</para>
/// </remarks>
public sealed class BusinessCalendar
{
    public const int MinutesPerDay = 24 * 60;

    /// <summary>How far ahead <see cref="Add"/> looks for open time before deciding a target is out of reach.</summary>
    public const int MaxSearchDays = 3660;

    private readonly TimeZoneInfo _zone;
    private readonly bool _alwaysOpen;
    private readonly (int Start, int End)[][] _week;
    private readonly HashSet<DateOnly> _holidays;

    public BusinessCalendar(TimeZoneInfo zone, bool alwaysOpen, IEnumerable<WorkingInterval> hours, IEnumerable<DateOnly> holidays)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(hours);
        ArgumentNullException.ThrowIfNull(holidays);

        _zone = zone;
        _alwaysOpen = alwaysOpen;
        _holidays = [.. holidays];
        var byDay = Enumerable.Range(0, 7).Select(_ => new List<(int Start, int End)>()).ToArray();
        foreach (var interval in hours)
        {
            if (!Enum.IsDefined(interval.Day) || interval.StartMinute < 0 || interval.EndMinute > MinutesPerDay || interval.StartMinute >= interval.EndMinute)
            {
                throw new ArgumentException($"Invalid working interval {interval}.", nameof(hours));
            }

            byDay[(int)interval.Day].Add((interval.StartMinute, interval.EndMinute));
        }

        _week = [.. byDay.Select(Merge)];
    }

    /// <summary>A calendar where every minute counts (24x7, no holidays).</summary>
    public static BusinessCalendar AlwaysOpen { get; } = new(TimeZoneInfo.Utc, alwaysOpen: true, [], []);

    /// <summary>False for a calendar with no working hours at all, in which business time never passes.</summary>
    public bool HasOpenTime => _alwaysOpen || Array.Exists(_week, day => day.Length > 0);

    /// <summary>Business time between two instants; zero when <paramref name="to"/> isn't after <paramref name="from"/>.</summary>
    public TimeSpan Between(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from || !HasOpenTime)
        {
            return TimeSpan.Zero;
        }

        if (_alwaysOpen)
        {
            return to - from;
        }

        var total = TimeSpan.Zero;
        var days = (int)Math.Min((to - from).TotalDays + 3, int.MaxValue);
        foreach (var (start, end) in Windows(from, days))
        {
            if (start >= to)
            {
                break;
            }

            var s = start > from ? start : from;
            var e = end < to ? end : to;
            if (e > s)
            {
                total += e - s;
            }
        }

        return total;
    }

    /// <summary>
    /// The instant at which <paramref name="duration"/> of business time has passed since <paramref name="from"/>,
    /// or null when the calendar has no open time within <see cref="MaxSearchDays"/> days to reach it.
    /// </summary>
    /// <remarks>The result always lies in or at the end of a working window, never in closed time.</remarks>
    public DateTimeOffset? Add(DateTimeOffset from, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return from;
        }

        if (_alwaysOpen)
        {
            return from + duration;
        }

        if (!HasOpenTime)
        {
            return null;
        }

        var remaining = duration;
        foreach (var (start, end) in Windows(from, MaxSearchDays))
        {
            var s = start > from ? start : from;
            if (end <= s)
            {
                continue;
            }

            var available = end - s;
            if (available >= remaining)
            {
                return s + remaining;
            }

            remaining -= available;
        }

        return null;
    }

    /// <summary>Working windows as UTC instants, in order, from the local day before <paramref name="from"/>'s for <paramref name="days"/> days.</summary>
    private IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> Windows(DateTimeOffset from, int days)
    {
        // A day earlier than needed costs little and covers any offset oddity around the first day.
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, _zone).DateTime).AddDays(-1);
        for (var i = 0; i <= days && day < DateOnly.MaxValue; i++, day = day.AddDays(1))
        {
            if (_holidays.Contains(day))
            {
                continue;
            }

            foreach (var (startMinute, endMinute) in _week[(int)day.DayOfWeek])
            {
                var start = ToInstant(day, startMinute);
                var end = ToInstant(day, endMinute);
                if (end > start)
                {
                    yield return (start, end);
                }
            }
        }
    }

    private DateTimeOffset ToInstant(DateOnly day, int minute)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).AddMinutes(minute);
        if (_zone.IsInvalidTime(local))
        {
            return TransitionInto(local);
        }

        // In the repeated hour the larger offset is the first occurrence (the earlier instant).
        var offset = _zone.IsAmbiguousTime(local) ? _zone.GetAmbiguousTimeOffsets(local).Max() : _zone.GetUtcOffset(local);
        return new DateTimeOffset(local.Ticks - offset.Ticks, TimeSpan.Zero);
    }

    /// <summary>For a local time the clocks skip, the instant they jump past it.</summary>
    private DateTimeOffset TransitionInto(DateTime local)
    {
        // Offset transitions are never a day apart, so the offsets a day either side are those around the gap.
        var before = _zone.GetUtcOffset(local.AddDays(-1));
        var after = _zone.GetUtcOffset(local.AddDays(1));
        var low = local.Ticks - after.Ticks;
        var high = local.Ticks - before.Ticks;
        if (high <= low)
        {
            return new DateTimeOffset(high, TimeSpan.Zero);
        }

        // Find the first instant whose local time has reached the skipped time: before it the clock reads earlier.
        while (high - low > 1)
        {
            var mid = low + ((high - low) / 2);
            var reads = TimeZoneInfo.ConvertTimeFromUtc(new DateTime(mid, DateTimeKind.Utc), _zone);
            if (reads >= local)
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }

        return new DateTimeOffset(high, TimeSpan.Zero);
    }

    private static (int Start, int End)[] Merge(List<(int Start, int End)> intervals)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var (start, end) in intervals.OrderBy(i => i.Start))
        {
            if (merged.Count > 0 && start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            }
            else
            {
                merged.Add((start, end));
            }
        }

        return [.. merged];
    }
}
