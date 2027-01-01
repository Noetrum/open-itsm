namespace Noetrum.Expressions;

/// <summary>Calendar days as someone in a time zone sees them.</summary>
public static class LocalDays
{
    /// <summary>The day it is in the zone at this moment.</summary>
    public static DateOnly DayOf(DateTimeOffset moment, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);

    /// <summary>The moment the day starts in the zone, in UTC. That's not always midnight: some clocks go forward at midnight.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone) => At(day, TimeOnly.MinValue, zone);

    /// <summary>
    /// The moment clocks in the zone show this time on this day, in UTC. A time the clocks skip is the first one after it,
    /// and one that comes twice is the first of the two.
    /// </summary>
    public static DateTimeOffset At(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var moment = day.ToDateTime(time);
        while (zone.IsInvalidTime(moment))
        {
            moment = new DateTime(moment.Ticks - (moment.Ticks % TimeSpan.FromMinutes(15).Ticks), moment.Kind).AddMinutes(15);
        }

        var offset = zone.IsAmbiguousTime(moment) ? zone.GetAmbiguousTimeOffsets(moment).Max() : zone.GetUtcOffset(moment);
        return new DateTimeOffset(Math.Clamp(moment.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), TimeSpan.Zero);
    }

    /// <summary>Whether it's an IANA time zone id (such as Europe/London, or UTC) that this server knows, whatever it runs on.</summary>
    public static bool IsIanaZone(string? id) =>
        id is { Length: > 0 and <= 64 }
        && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)
        && (id == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _));
}
