namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class ApprovalOptionsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("01:00:00", true)]
    [InlineData("90.00:00:00", true)]
    [InlineData("00:59:00", false)]
    [InlineData("91.00:00:00", false)]
    public void Expiry_is_off_or_between_an_hour_and_ninety_days(string? expireAfter, bool valid)
    {
        var options = new ApprovalOptions { ExpireAfter = expireAfter is null ? null : TimeSpan.Parse(expireAfter, System.Globalization.CultureInfo.InvariantCulture) };
        Assert.Equal(valid, options.IsValid());
    }

    [Fact]
    public void Expiry_doesnt_excuse_invalid_reminder_settings()
    {
        Assert.False(new ApprovalOptions { ExpireAfter = TimeSpan.FromDays(3), MaxReminders = 11 }.IsValid());
    }
}
