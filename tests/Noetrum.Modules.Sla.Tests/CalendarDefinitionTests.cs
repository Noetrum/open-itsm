using Noetrum.Modules.Sla.Application;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Tests;

public sealed class CalendarDefinitionTests
{
    private static readonly WorkingHoursDto[] NineToFive = [new(DayOfWeek.Monday, "09:00", "17:00")];

    private static CalendarDefinition Definition(
        string timeZone = "Europe/London", bool alwaysOpen = false, IReadOnlyList<WorkingHoursDto>? hours = null, IReadOnlyList<HolidayDto>? holidays = null) =>
        CalendarDefinition.From(new CreateSlaCalendarRequest("uk", "UK office", timeZone, alwaysOpen, hours ?? NineToFive, holidays));

    private static string[] Fields(CalendarDefinition definition) =>
        [.. definition.Validate().OfType<(string Field, string Message)>().Select(c => c.Field)];

    [Theory]
    [InlineData("00:00", false, 0)]
    [InlineData("09:30", false, 570)]
    [InlineData("23:59", false, 1439)]
    [InlineData("24:00", true, 1440)]
    public void Times_parse_as_minutes(string text, bool endOfDay, int minutes)
    {
        Assert.True(CalendarDefinition.TryParseTime(text, endOfDay, out var parsed));
        Assert.Equal(minutes, parsed);
    }

    [Theory]
    [InlineData("24:00", false)]
    [InlineData("24:01", true)]
    [InlineData("9:00", false)]
    [InlineData("09:60", false)]
    [InlineData("09.00", false)]
    [InlineData("+9:00", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Malformed_times_are_rejected(string? text, bool endOfDay) =>
        Assert.False(CalendarDefinition.TryParseTime(text, endOfDay, out _));

    [Fact]
    public void A_sound_definition_passes() => Assert.Empty(Fields(Definition(holidays: [new(new DateOnly(2026, 12, 25), "Christmas")])));

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("")]
    [InlineData("GMT Standard Time")]
    public void Time_zones_must_be_known_iana_ids(string zone) => Assert.Equal(["timeZone"], Fields(Definition(timeZone: zone)));

    [Theory]
    [InlineData("UTC")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Kolkata")]
    public void Iana_ids_are_accepted(string zone) => Assert.Empty(Fields(Definition(timeZone: zone)));

    [Fact]
    public void Working_hours_must_be_ordered_and_must_not_overlap()
    {
        Assert.Equal(["hours[0]"], Fields(Definition(hours: [new(DayOfWeek.Monday, "17:00", "09:00")])));
        Assert.Equal(["hours[0]"], Fields(Definition(hours: [new(DayOfWeek.Monday, "22:00", "06:00")])));
        Assert.Equal(["hours"], Fields(Definition(hours: [new(DayOfWeek.Monday, "09:00", "13:00"), new(DayOfWeek.Monday, "12:00", "17:00")])));
        Assert.Empty(Fields(Definition(hours: [new(DayOfWeek.Monday, "09:00", "12:00"), new(DayOfWeek.Monday, "12:00", "17:00"), new(DayOfWeek.Tuesday, "00:00", "24:00")])));
        Assert.Equal(["hours"], Fields(Definition(hours: [])));
        Assert.Equal(["hours[0].day"], Fields(Definition(hours: [new((DayOfWeek)9, "09:00", "17:00")])));
    }

    [Fact]
    public void Always_open_calendars_have_no_hours_or_holidays()
    {
        Assert.Empty(Fields(Definition(alwaysOpen: true, hours: [])));
        Assert.Equal(["alwaysOpen"], Fields(Definition(alwaysOpen: true)));
        Assert.Equal(["alwaysOpen"], Fields(Definition(alwaysOpen: true, hours: [], holidays: [new(new DateOnly(2026, 12, 25))])));
    }

    [Fact]
    public void Holidays_are_listed_once()
    {
        var christmas = new DateOnly(2026, 12, 25);
        Assert.Equal(["holidays"], Fields(Definition(holidays: [new(christmas), new(christmas, "Again")])));
        Assert.Equal(["holidays"], Fields(Definition(holidays: [new(christmas, new string('x', 101))])));
    }

    [Fact]
    public void A_stored_definition_round_trips_and_builds_its_arithmetic()
    {
        var calendar = new SlaCalendar(Guid.NewGuid(), "uk", "UK office", "Europe/London");
        Definition(hours: [new(DayOfWeek.Tuesday, "13:00", "17:00"), new(DayOfWeek.Tuesday, "09:00", "12:00")], holidays: [new(new DateOnly(2027, 1, 12), "  ")]).ApplyTo(calendar);

        var dto = CalendarDefinition.ToDto(calendar);
        Assert.Equal([new WorkingHoursDto(DayOfWeek.Tuesday, "09:00", "12:00"), new WorkingHoursDto(DayOfWeek.Tuesday, "13:00", "17:00")], dto.Hours);
        Assert.Equal([new HolidayDto(new DateOnly(2027, 1, 12))], dto.Holidays);

        // Tuesday 2027-01-05 has seven hours; Tuesday the 12th is a holiday.
        var arithmetic = CalendarDefinition.Build(calendar);
        var tuesday = new DateTimeOffset(2027, 1, 5, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromHours(7), arithmetic.Between(tuesday, tuesday.AddDays(1)));
        Assert.Equal(TimeSpan.FromHours(7), arithmetic.Between(tuesday, tuesday.AddDays(14)));
    }

    [Fact]
    public void Always_open_builds_a_24x7_calendar()
    {
        var calendar = new SlaCalendar(Guid.NewGuid(), "always", "24x7", "UTC") { AlwaysOpen = true };
        Assert.Same(BusinessCalendar.AlwaysOpen, CalendarDefinition.Build(calendar));
    }
}
