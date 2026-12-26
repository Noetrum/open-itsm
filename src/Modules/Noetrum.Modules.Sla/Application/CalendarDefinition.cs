using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

/// <summary>A calendar's definition as the API sends it, its validation, its stored JSON and its business-time arithmetic.</summary>
internal sealed record CalendarDefinition(string Name, string? Description, string TimeZone, bool AlwaysOpen, IReadOnlyList<WorkingHoursDto> Hours, IReadOnlyList<HolidayDto> Holidays)
{
    public const int MaxIntervals = 70;
    public const int MaxHolidays = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static CalendarDefinition From(CreateSlaCalendarRequest r) =>
        new(r.Name, NullIfBlank(r.Description), r.TimeZone?.Trim() ?? string.Empty, r.AlwaysOpen, r.Hours ?? [], r.Holidays ?? []);

    public static CalendarDefinition From(UpdateSlaCalendarRequest r) =>
        new(r.Name, NullIfBlank(r.Description), r.TimeZone?.Trim() ?? string.Empty, r.AlwaysOpen, r.Hours ?? [], r.Holidays ?? []);

    public static SlaCalendarDto ToDto(SlaCalendar calendar) =>
        new(calendar.Key, calendar.Name, calendar.Description, calendar.TimeZone, calendar.AlwaysOpen, ReadHours(calendar.Hours), ReadHolidays(calendar.Holidays));

    /// <summary>The calendar's arithmetic. Throws when its time zone is unknown on this server.</summary>
    public static BusinessCalendar Build(SlaCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (calendar.AlwaysOpen)
        {
            return BusinessCalendar.AlwaysOpen;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(calendar.TimeZone);
        var hours = ReadHours(calendar.Hours)
            .Select(h => TryParseTime(h.Start, endOfDay: false, out var start) && TryParseTime(h.End, endOfDay: true, out var end)
                ? new WorkingInterval(h.Day, start, end)
                : throw new InvalidOperationException($"Calendar '{calendar.Key}' has invalid working hours."));
        return new BusinessCalendar(zone, alwaysOpen: false, hours, ReadHolidays(calendar.Holidays).Select(h => h.Date));
    }

    public IEnumerable<(string Field, string Message)?> Validate()
    {
        yield return string.IsNullOrWhiteSpace(Name) ? ("name", "Name is required.") : Name.Length > 100 ? ("name", "Name must be at most 100 characters.") : null;
        yield return Description?.Length > 1000 ? ("description", "Description must be at most 1000 characters.") : null;
        yield return IsIanaZone(TimeZone) ? null : ("timeZone", "Use an IANA time zone id this server knows, such as Europe/London, America/New_York or UTC.");

        if (AlwaysOpen)
        {
            yield return Hours.Count > 0 || Holidays.Count > 0 ? ("alwaysOpen", "A 24x7 calendar has no working hours or holidays.") : null;
            yield break;
        }

        if (Hours.Count is 0 or > MaxIntervals)
        {
            yield return ("hours", $"Give between 1 and {MaxIntervals} working intervals, or make the calendar always open.");
        }

        var parsed = new List<(DayOfWeek Day, int Start, int End)>();
        for (var i = 0; i < Hours.Count; i++)
        {
            var h = Hours[i];
            if (h is null || !Enum.IsDefined(h.Day))
            {
                yield return ($"hours[{i}].day", "Use a day of the week, such as Monday.");
            }
            else if (!TryParseTime(h.Start, endOfDay: false, out var start) || !TryParseTime(h.End, endOfDay: true, out var end))
            {
                yield return ($"hours[{i}]", "Times are HH:mm, from 00:00 to 24:00.");
            }
            else if (end <= start)
            {
                yield return ($"hours[{i}]", "The end must be after the start. Split overnight hours into two intervals.");
            }
            else
            {
                parsed.Add((h.Day, start, end));
            }
        }

        foreach (var day in parsed.GroupBy(p => p.Day))
        {
            var ordered = day.OrderBy(p => p.Start).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].Start < ordered[i - 1].End)
                {
                    yield return ("hours", $"Working intervals on {day.Key} overlap.");
                    break;
                }
            }
        }

        if (Holidays.Count > MaxHolidays)
        {
            yield return ("holidays", $"At most {MaxHolidays} holidays.");
        }

        if (Holidays.Any(h => h is null) || Holidays.Where(h => h is not null).Select(h => h.Date).Distinct().Count() != Holidays.Count)
        {
            yield return ("holidays", "List each date once.");
        }

        if (Holidays.Any(h => h?.Name?.Length > 100))
        {
            yield return ("holidays", "Holiday names must be at most 100 characters.");
        }
    }

    public void ApplyTo(SlaCalendar calendar)
    {
        calendar.Name = Name.Trim();
        calendar.Description = Description;
        calendar.TimeZone = TimeZone;
        calendar.AlwaysOpen = AlwaysOpen;
        calendar.Hours = JsonSerializer.SerializeToNode(
            Hours.OrderBy(h => h.Day).ThenBy(h => h.Start, StringComparer.Ordinal).ToList(), Json) ?? new JsonArray();
        calendar.Holidays = JsonSerializer.SerializeToNode(
            Holidays.Select(h => h with { Name = NullIfBlank(h.Name) }).OrderBy(h => h.Date).ToList(), Json) ?? new JsonArray();
    }

    /// <summary>Parses <c>HH:mm</c> into minutes from midnight; <c>24:00</c> only when <paramref name="endOfDay"/>.</summary>
    public static bool TryParseTime(string? text, bool endOfDay, out int minutes)
    {
        minutes = 0;
        if (text is not { Length: 5 } || text[2] != ':'
            || !int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var mins)
            || mins > 59)
        {
            return false;
        }

        minutes = (hours * 60) + mins;
        return hours < 24 || (endOfDay && minutes == BusinessCalendar.MinutesPerDay);
    }

    private static bool IsIanaZone(string id) =>
        id.Length is > 0 and <= 64
        && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)
        && (id == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _));

    private static List<WorkingHoursDto> ReadHours(JsonNode hours) => hours.Deserialize<List<WorkingHoursDto>>(Json) ?? [];

    private static List<HolidayDto> ReadHolidays(JsonNode holidays) => holidays.Deserialize<List<HolidayDto>>(Json) ?? [];

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
