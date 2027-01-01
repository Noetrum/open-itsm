using System.Globalization;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class RecurrenceTests
{
    private static Recurrence At(string time, string zone = "UTC", string startsOn = "2027-01-01") =>
        new() { Time = TimeOnly.Parse(time, CultureInfo.InvariantCulture), TimeZone = zone, StartsOn = Day(startsOn) };

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string[] Next(Recurrence recurrence, string after, int count)
    {
        var moment = DateTimeOffset.Parse(after, CultureInfo.InvariantCulture);
        var times = new List<string>();
        while (times.Count < count && recurrence.Next(moment) is { } next)
        {
            Assert.True(next > moment);
            times.Add(next.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture));
            moment = next;
        }

        return [.. times];
    }

    [Fact]
    public void Days_are_counted_from_the_first_one()
    {
        var every3 = At("08:00") with { Every = 3 };
        Assert.Equal(["2027-01-01T08:00", "2027-01-04T08:00", "2027-01-07T08:00"], Next(every3, "2026-06-01T00:00Z", 3));

        // At the moment itself, it's the next one.
        Assert.Equal(["2027-01-04T08:00"], Next(every3, "2027-01-01T08:00Z", 1));
        Assert.Equal(["2027-07-03T08:00"], Next(every3, "2027-07-01T09:00Z", 1));
    }

    [Fact]
    public void Weeks_start_on_Monday_and_can_have_several_days()
    {
        // 1 January 2027 is a Friday, so that week has only its Friday.
        var fortnightly = At("09:30") with { Unit = RecurrenceUnit.Week, Every = 2, Weekdays = [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Friday] };
        Assert.Equal(["2027-01-01T09:30", "2027-01-03T09:30", "2027-01-11T09:30", "2027-01-15T09:30", "2027-01-17T09:30", "2027-01-25T09:30"], Next(fortnightly, "2026-12-01T00:00Z", 6));
    }

    [Fact]
    public void Short_months_use_their_last_day()
    {
        var monthly = At("00:00") with { Unit = RecurrenceUnit.Month, DayOfMonth = 31 };
        Assert.Equal(["2027-01-31T00:00", "2027-02-28T00:00", "2027-03-31T00:00", "2027-04-30T00:00"], Next(monthly, "2027-01-01T00:00Z", 4));
        Assert.Equal(["2028-02-29T00:00"], Next(monthly, "2028-02-01T00:00Z", 1));

        // The first turn's day is over when it starts, so the next turn is the first.
        Assert.Equal(["2027-04-15T00:00"], Next(At("00:00", startsOn: "2027-01-20") with { Unit = RecurrenceUnit.Month, Every = 3, DayOfMonth = 15 }, "2027-01-01T00:00Z", 1));
    }

    [Theory]
    [InlineData(1, DayOfWeek.Friday, "2027-01-01", "2027-02-05")]
    [InlineData(2, DayOfWeek.Tuesday, "2027-01-12", "2027-02-09")]
    [InlineData(4, DayOfWeek.Thursday, "2027-01-28", "2027-02-25")]
    [InlineData(-1, DayOfWeek.Sunday, "2027-01-31", "2027-02-28")]
    [InlineData(-1, DayOfWeek.Monday, "2027-01-25", "2027-02-22")]
    public void Months_can_go_by_weekday(int week, DayOfWeek weekday, string first, string second)
    {
        var monthly = At("12:00") with { Unit = RecurrenceUnit.Month, WeekOfMonth = week, Weekdays = [weekday] };
        Assert.Equal([$"{first}T12:00", $"{second}T12:00"], Next(monthly, "2026-12-31T00:00Z", 2));
    }

    [Fact]
    public void It_keeps_to_the_clocks_of_its_time_zone()
    {
        // Berlin's clocks skip 02:00 to 03:00 on 28 March 2027, and show it twice on 31 October.
        var nightly = At("02:30", "Europe/Berlin");
        Assert.Equal(["2027-03-27T01:30", "2027-03-28T01:00", "2027-03-29T00:30"], Next(nightly, "2027-03-26T12:00Z", 3));
        Assert.Equal(["2027-10-31T00:30", "2027-11-01T01:30"], Next(nightly, "2027-10-30T12:00Z", 2));

        // The day is that of the time zone, here already the next one.
        Assert.Equal(["2026-12-31T18:00"], Next(At("08:00", "Pacific/Kiritimati"), "2026-12-01T00:00Z", 1));
    }

    [Fact]
    public void It_ends_after_its_last_day()
    {
        var short_ = At("08:00") with { EndsOn = Day("2027-01-02") };
        Assert.Equal(["2027-01-01T08:00", "2027-01-02T08:00"], Next(short_, "2026-12-01T00:00Z", 5));
        Assert.Null((At("08:00") with { Unit = RecurrenceUnit.Month, Every = 99, DayOfMonth = 31 }).Next(new DateTimeOffset(2100, 12, 31, 0, 0, 0, TimeSpan.Zero)));
    }
}
