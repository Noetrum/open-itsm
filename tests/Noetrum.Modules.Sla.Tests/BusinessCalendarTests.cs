using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Tests;

public sealed class BusinessCalendarTests
{
    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0, int year = 2027) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static WorkingInterval Hours(DayOfWeek day, int startHour, int endHour, int startMinute = 0, int endMinute = 0) =>
        new(day, (startHour * 60) + startMinute, (endHour * 60) + endMinute);

    /// <summary>Monday to Friday, 09:00-17:00 in <paramref name="zone"/> (UTC by default).</summary>
    private static BusinessCalendar OfficeHours(TimeZoneInfo? zone = null, params DateOnly[] holidays) =>
        new(zone ?? TimeZoneInfo.Utc, alwaysOpen: false, Weekdays.Select(d => Hours(d, 9, 17)), holidays);

    private static BusinessCalendar AllDay(TimeZoneInfo zone) =>
        new(zone, alwaysOpen: false, Enum.GetValues<DayOfWeek>().Select(d => Hours(d, 0, 24)), []);

    [Fact]
    public void Always_open_counts_every_minute()
    {
        var calendar = BusinessCalendar.AlwaysOpen;
        Assert.Equal(TimeSpan.FromDays(3), calendar.Between(Utc(1, 1, 8), Utc(1, 4, 8)));
        Assert.Equal(Utc(1, 3, 10), calendar.Add(Utc(1, 1, 8), TimeSpan.FromHours(50)));
        Assert.True(calendar.HasOpenTime);
    }

    [Fact]
    public void Time_outside_working_hours_doesnt_count()
    {
        var calendar = OfficeHours();

        // 2027-01-04 is a Monday. Half an hour on Monday, then the rest on Tuesday morning.
        Assert.Equal(Utc(1, 5, 9, 30), calendar.Add(Utc(1, 4, 16, 30), TimeSpan.FromHours(1)));
        Assert.Equal(TimeSpan.FromHours(1), calendar.Between(Utc(1, 4, 16, 30), Utc(1, 5, 9, 30)));

        // Exactly a working day from the opening ends at closing time, not the next morning.
        Assert.Equal(Utc(1, 4, 17), calendar.Add(Utc(1, 4, 9), TimeSpan.FromHours(8)));
    }

    [Fact]
    public void Weekends_are_skipped()
    {
        var calendar = OfficeHours();

        // Friday 16:00 to Monday 10:00 is one hour on Friday and one on Monday.
        Assert.Equal(TimeSpan.FromHours(2), calendar.Between(Utc(1, 8, 16), Utc(1, 11, 10)));
        Assert.Equal(Utc(1, 11, 10), calendar.Add(Utc(1, 8, 16), TimeSpan.FromHours(2)));

        // Starting on Saturday, the clock starts at Monday's opening.
        Assert.Equal(Utc(1, 11, 9, 15), calendar.Add(Utc(1, 9, 11), TimeSpan.FromMinutes(15)));
        Assert.Equal(TimeSpan.Zero, calendar.Between(Utc(1, 9, 0), Utc(1, 11, 9)));
    }

    [Fact]
    public void Several_intervals_a_day_skip_the_gaps()
    {
        var calendar = new BusinessCalendar(TimeZoneInfo.Utc, false, Weekdays.SelectMany(d => new[] { Hours(d, 9, 12), Hours(d, 13, 17) }), []);

        Assert.Equal(Utc(1, 4, 14), calendar.Add(Utc(1, 4, 11), TimeSpan.FromHours(2)));
        Assert.Equal(TimeSpan.FromHours(7), calendar.Between(Utc(1, 4, 0), Utc(1, 5, 0)));
    }

    [Fact]
    public void Overlapping_or_touching_intervals_are_merged()
    {
        var calendar = new BusinessCalendar(TimeZoneInfo.Utc, false, [Hours(DayOfWeek.Monday, 9, 12), Hours(DayOfWeek.Monday, 11, 14), Hours(DayOfWeek.Monday, 14, 15)], []);
        Assert.Equal(TimeSpan.FromHours(6), calendar.Between(Utc(1, 4, 0), Utc(1, 5, 0)));
    }

    [Fact]
    public void Holidays_are_closed_all_day()
    {
        var calendar = OfficeHours(holidays: new DateOnly(2027, 1, 5));

        // Tuesday is a holiday, so Monday's last half hour continues on Wednesday.
        Assert.Equal(Utc(1, 6, 9, 30), calendar.Add(Utc(1, 4, 16, 30), TimeSpan.FromHours(1)));
        Assert.Equal(TimeSpan.FromHours(16), calendar.Between(Utc(1, 4, 0), Utc(1, 7, 0)));
    }

    [Fact]
    public void Holidays_are_local_days_of_the_calendars_zone()
    {
        // New York's 2027-01-05 runs from 05:00 UTC on the 5th to 05:00 UTC on the 6th.
        var calendar = new BusinessCalendar(NewYork, false, Enum.GetValues<DayOfWeek>().Select(d => Hours(d, 0, 24)), [new DateOnly(2027, 1, 5)]);
        Assert.Equal(TimeSpan.FromHours(5), calendar.Between(Utc(1, 5, 0), Utc(1, 6, 0)));
        Assert.Equal(Utc(1, 6, 5, 1), calendar.Add(Utc(1, 5, 4, 59), TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void Hours_are_wall_clock_times_in_the_zone()
    {
        var calendar = OfficeHours(London);

        // Winter: London is on UTC. Summer: 09:00 BST is 08:00 UTC.
        Assert.Equal(Utc(1, 4, 10), calendar.Add(Utc(1, 4, 6), TimeSpan.FromHours(1)));
        Assert.Equal(Utc(7, 5, 9), calendar.Add(Utc(7, 5, 6), TimeSpan.FromHours(1)));
        Assert.Equal(TimeSpan.FromHours(8), calendar.Between(Utc(7, 5, 0), Utc(7, 6, 0)));
    }

    [Fact]
    public void Office_hours_keep_their_length_across_a_clock_change()
    {
        // New York moves to daylight time on Sunday 2027-03-14. Friday 16:00 EST is 21:00 UTC; Monday 10:00 EDT is 14:00 UTC.
        var calendar = OfficeHours(NewYork);
        Assert.Equal(TimeSpan.FromHours(2), calendar.Between(Utc(3, 12, 21), Utc(3, 15, 14)));
        Assert.Equal(Utc(3, 15, 14), calendar.Add(Utc(3, 12, 21), TimeSpan.FromHours(2)));
        Assert.Equal(TimeSpan.FromHours(16), calendar.Between(Utc(3, 12, 0), Utc(3, 16, 0)));
    }

    [Fact]
    public void A_whole_day_is_23_hours_when_clocks_go_forward_and_25_when_they_go_back()
    {
        // Open all day on Sundays only. 2027-03-28 and 2027-10-31 are the Sundays London's clocks change.
        var calendar = new BusinessCalendar(London, false, [Hours(DayOfWeek.Sunday, 0, 24)], []);
        Assert.Equal(TimeSpan.FromHours(23), calendar.Between(Utc(3, 25, 0), Utc(4, 1, 0)));
        Assert.Equal(TimeSpan.FromHours(25), calendar.Between(Utc(10, 28, 0), Utc(11, 4, 0)));
        Assert.Equal(TimeSpan.FromHours(24), calendar.Between(Utc(7, 1, 0), Utc(7, 8, 0)));

        // A day's worth of business time from the start of the short Sunday ends a week later.
        Assert.Equal(Utc(4, 4, 0), calendar.Add(Utc(3, 28, 0), TimeSpan.FromHours(24)));
    }

    [Fact]
    public void A_bound_in_the_skipped_hour_moves_to_the_clock_change()
    {
        // 01:30-03:00 local on the day clocks jump from 01:00 GMT to 02:00 BST: open from the jump (01:00 UTC) to 03:00 BST (02:00 UTC).
        var calendar = new BusinessCalendar(London, false, [Hours(DayOfWeek.Sunday, 1, 3, startMinute: 30)], []);
        Assert.Equal(TimeSpan.FromHours(1), calendar.Between(Utc(3, 28, 0), Utc(3, 28, 12)));
        Assert.Equal(Utc(3, 28, 1, 10), calendar.Add(Utc(3, 27, 12), TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void A_bound_in_the_repeated_hour_means_its_first_occurrence()
    {
        // 01:30-02:30 local on the day clocks go back from 02:00 BST to 01:00 GMT: from 01:30 BST (00:30 UTC) to 02:30 GMT (02:30 UTC).
        var calendar = new BusinessCalendar(London, false, [Hours(DayOfWeek.Sunday, 1, 2, startMinute: 30, endMinute: 30)], []);
        Assert.Equal(TimeSpan.FromHours(2), calendar.Between(Utc(10, 31, 0), Utc(10, 31, 12)));
        Assert.Equal(Utc(10, 31, 0, 40), calendar.Add(Utc(10, 30, 12), TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void Overnight_shifts_are_two_intervals_that_join_up()
    {
        var calendar = new BusinessCalendar(TimeZoneInfo.Utc, false, [Hours(DayOfWeek.Monday, 22, 24), Hours(DayOfWeek.Tuesday, 0, 6)], []);
        Assert.Equal(Utc(1, 5, 2), calendar.Add(Utc(1, 4, 22), TimeSpan.FromHours(4)));
        Assert.Equal(TimeSpan.FromHours(8), calendar.Between(Utc(1, 4, 12), Utc(1, 5, 12)));

        // After Tuesday 06:00 the next shift is the following Monday night.
        Assert.Equal(Utc(1, 11, 22, 30), calendar.Add(Utc(1, 5, 5, 30), TimeSpan.FromHours(1)));
    }

    [Fact]
    public void A_calendar_without_hours_never_reaches_a_target()
    {
        var calendar = new BusinessCalendar(TimeZoneInfo.Utc, false, [], []);
        Assert.False(calendar.HasOpenTime);
        Assert.Null(calendar.Add(Utc(1, 4, 9), TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.Zero, calendar.Between(Utc(1, 4, 9), Utc(2, 4, 9)));
    }

    [Fact]
    public void Targets_beyond_the_search_horizon_are_unreachable()
    {
        // One hour a week for ten years is about 523 hours.
        var calendar = new BusinessCalendar(TimeZoneInfo.Utc, false, [Hours(DayOfWeek.Monday, 9, 10)], []);
        Assert.Null(calendar.Add(Utc(1, 4, 9), TimeSpan.FromHours(600)));
        Assert.NotNull(calendar.Add(Utc(1, 4, 9), TimeSpan.FromHours(400)));
    }

    [Fact]
    public void Zero_and_negative_spans_are_empty()
    {
        var calendar = OfficeHours();
        Assert.Equal(Utc(1, 9, 3), calendar.Add(Utc(1, 9, 3), TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, calendar.Between(Utc(1, 4, 12), Utc(1, 4, 10)));
    }

    [Theory]
    [InlineData(-1, 60)]
    [InlineData(600, 600)]
    [InlineData(600, 1441)]
    public void Invalid_intervals_are_rejected(int start, int end) =>
        Assert.Throws<ArgumentException>(() => new BusinessCalendar(TimeZoneInfo.Utc, false, [new WorkingInterval(DayOfWeek.Monday, start, end)], []));

    [Fact]
    public void Adding_and_measuring_agree_everywhere()
    {
        // Property check over many starts and durations, including the clock changes and a holiday.
        var calendars = new[]
        {
            OfficeHours(London, new DateOnly(2027, 3, 29)),
            AllDay(NewYork),
            new BusinessCalendar(London, false, Enum.GetValues<DayOfWeek>().SelectMany(d => new[] { Hours(d, 0, 2), Hours(d, 1, 3, startMinute: 30), Hours(d, 20, 24) }), []),
        };
        var random = new Random(20271031);
        foreach (var calendar in calendars)
        {
            for (var i = 0; i < 300; i++)
            {
                var from = Utc(3, 20, 0).AddMinutes(random.Next(0, 60 * 24 * 240));
                var duration = TimeSpan.FromMinutes(random.Next(1, 60 * 24 * 10));
                var at = calendar.Add(from, duration);
                Assert.NotNull(at);
                Assert.Equal(duration, calendar.Between(from, at.Value));
                Assert.True(calendar.Between(from, at.Value.AddTicks(-1)) < duration);
            }
        }
    }
}
