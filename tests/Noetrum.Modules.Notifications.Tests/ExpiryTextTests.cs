using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Domain;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Tests;

public sealed class ExpiryTextTests
{
    private static readonly DateOnly On = new(2027, 1, 3);

    private static ItemsExpiringPayload Reminder(int count, params ExpiringDate[] dates) => new(Guid.NewGuid(), null, count, dates);

    private static ExpiringDate Date(string name, ExpiryKind what = ExpiryKind.Item, bool passed = false) => new(Guid.NewGuid(), name, what, On, passed);

    [Theory]
    [InlineData(ExpiryKind.Item, false, "www expires on 3 Jan 2027")]
    [InlineData(ExpiryKind.Item, true, "www expired on 3 Jan 2027")]
    [InlineData(ExpiryKind.Warranty, false, "www warranty ends on 3 Jan 2027")]
    [InlineData(ExpiryKind.Support, true, "www support ended on 3 Jan 2027")]
    public void One_date_is_named_in_the_summary(ExpiryKind what, bool passed, string expected) =>
        Assert.Equal(expected, ExpiryText.Summary(NotificationWords.English, Reminder(1, Date("www", what, passed))));

    [Fact]
    public void Long_or_multi_line_names_stay_one_line_and_keep_the_date()
    {
        var summary = ExpiryText.Summary(NotificationWords.English, Reminder(1, Date("a\r\nBcc: x " + new string('n', 400))));

        Assert.True(summary.Length <= Notification.SummaryMaxLength);
        Assert.DoesNotContain('\n', summary);
        Assert.EndsWith("expires on 3 Jan 2027", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Several_dates_are_counted_and_listed()
    {
        var reminder = Reminder(25, Date("www"), Date("vpn", passed: true));

        Assert.Equal("25 expiry dates of configuration items you look after have passed or are coming up", ExpiryText.Summary(NotificationWords.English, reminder));
        Assert.Equal(["www expires on 3 Jan 2027", "vpn expired on 3 Jan 2027", "and 23 more"], ExpiryText.Lines(NotificationWords.English, reminder));
    }
}
