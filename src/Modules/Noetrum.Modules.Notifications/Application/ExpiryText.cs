using System.Globalization;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Notifications.Domain;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>The words of expiry reminders.</summary>
internal static class ExpiryText
{
    private const int NamesShown = 3;

    /// <summary>"www.example.com expires on 3 Jan 2027", or "4 configuration items have expired or expire soon".</summary>
    public static string Summary(ItemsExpiringPayload reminder)
    {
        if (reminder.Count == 1)
        {
            // Cut the name, not the date.
            var date = reminder.Dates[0];
            var phrase = Phrase(date);
            return $"{NotificationText.Truncate(NotificationText.OneLine(date.ItemName), Notification.SummaryMaxLength - phrase.Length - 1)} {phrase}";
        }

        var (passed, upcoming) = (reminder.Dates.Any(d => d.HasPassed), reminder.Dates.Any(d => !d.HasPassed) || reminder.Count > reminder.Dates.Count);
        var when = (passed, upcoming) switch
        {
            (true, true) => "have passed or are coming up",
            (true, false) => "have passed",
            _ => "are coming up",
        };
        return $"{reminder.Count} expiry dates of configuration items you look after {when}";
    }

    public static string Names(ItemsExpiringPayload reminder)
    {
        var names = reminder.Dates.Select(d => NotificationText.OneLine(d.ItemName)).Distinct(StringComparer.Ordinal).Take(NamesShown);
        return string.Join(", ", names) + (reminder.Count > NamesShown ? ", …" : string.Empty);
    }

    /// <summary>One line per date, and how many more there are.</summary>
    public static IReadOnlyList<string> Lines(ItemsExpiringPayload reminder)
    {
        var lines = reminder.Dates.Select(d => $"{NotificationText.OneLine(d.ItemName)} {Phrase(d)}").ToList();
        if (reminder.Count > reminder.Dates.Count)
        {
            lines.Add($"and {reminder.Count - reminder.Dates.Count} more");
        }

        return lines;
    }

    private static string Phrase(ExpiringDate date)
    {
        var what = (date.What, date.HasPassed) switch
        {
            (ExpiryKind.Warranty, false) => "warranty ends",
            (ExpiryKind.Warranty, true) => "warranty ended",
            (ExpiryKind.Support, false) => "support ends",
            (ExpiryKind.Support, true) => "support ended",
            (_, false) => "expires",
            (_, true) => "expired",
        };
        return $"{what} on {date.On.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
    }
}
