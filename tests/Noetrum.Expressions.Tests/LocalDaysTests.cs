namespace Noetrum.Expressions.Tests;

public sealed class LocalDaysTests
{
    [Theory]
    [InlineData("2026-12-30", "UTC", "2026-12-30T00:00:00Z")]
    [InlineData("2026-12-30", "Europe/Berlin", "2026-12-29T23:00:00Z")]
    [InlineData("2026-07-01", "Europe/Berlin", "2026-06-30T22:00:00Z")]

    // Clocks go forward at midnight, so the day starts at 01:00.
    [InlineData("2018-11-04", "America/Sao_Paulo", "2018-11-04T03:00:00Z")]

    // Clocks go back from 01:00 to midnight: the first midnight counts.
    [InlineData("2026-11-01", "America/Havana", "2026-11-01T04:00:00Z")]
    [InlineData("0001-01-01", "Asia/Tokyo", "0001-01-01T00:00:00Z")]
    public void A_day_starts_when_it_does_there(string day, string zone, string expected) =>
        Assert.Equal(expected, LocalDays.StartOf(DateOnly.Parse(day, null), TimeZoneInfo.FindSystemTimeZoneById(zone)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", null));

    [Theory]
    [InlineData("Pacific/Kiritimati", "2026-12-31")]
    [InlineData("UTC", "2026-12-30")]
    [InlineData("Pacific/Pago_Pago", "2026-12-30")]
    public void A_moment_is_on_different_days_in_different_zones(string zone, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, null), LocalDays.DayOf(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.FindSystemTimeZoneById(zone)));
}
