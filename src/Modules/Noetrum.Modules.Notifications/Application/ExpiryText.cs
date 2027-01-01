using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Domain;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>The words of expiry reminders.</summary>
internal static class ExpiryText
{
    private const int NamesShown = 3;

    /// <summary>"www.example.com expires on 3 Jan 2027", or "4 expiry dates of configuration items you look after are coming up".</summary>
    public static string Summary(NotificationWords words, ItemsExpiringPayload reminder)
    {
        if (reminder.Count == 1)
        {
            // Cut the name, not the date.
            var date = reminder.Dates[0];
            var phrase = words.Expiry(date.What, date.HasPassed, date.On);
            return $"{NotificationText.Truncate(NotificationText.OneLine(date.ItemName), Notification.SummaryMaxLength - phrase.Length - 1)} {phrase}";
        }

        var (passed, upcoming) = (reminder.Dates.Any(d => d.HasPassed), reminder.Dates.Any(d => !d.HasPassed) || reminder.Count > reminder.Dates.Count);
        return words.ExpiryDates(reminder.Count, passed, upcoming);
    }

    public static string Names(ItemsExpiringPayload reminder)
    {
        var names = reminder.Dates.Select(d => NotificationText.OneLine(d.ItemName)).Distinct(StringComparer.Ordinal).Take(NamesShown);
        return string.Join(", ", names) + (reminder.Count > NamesShown ? ", …" : string.Empty);
    }

    /// <summary>One line per date, and how many more there are.</summary>
    public static IReadOnlyList<string> Lines(NotificationWords words, ItemsExpiringPayload reminder)
    {
        var lines = reminder.Dates.Select(d => $"{NotificationText.OneLine(d.ItemName)} {words.Expiry(d.What, d.HasPassed, d.On)}").ToList();
        if (reminder.Count > reminder.Dates.Count)
        {
            lines.Add(words.AndMore(reminder.Count - reminder.Dates.Count));
        }

        return lines;
    }
}
