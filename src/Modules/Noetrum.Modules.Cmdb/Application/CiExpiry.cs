using System.Globalization;
using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Which of an item's dates run out, and when that's worth a reminder.</summary>
internal static class CiExpiry
{
    /// <summary>The second reminder comes this many days before the date.</summary>
    public const int ImminentDays = 7;

    /// <summary>
    /// Dates that passed longer ago than this get no reminder, so turning reminders on (or importing old records)
    /// doesn't raise years of expired warranties.
    /// </summary>
    public const int PassedDays = 7;

    /// <summary>What the list's "expiring" filter covers when reminders are turned off.</summary>
    public const int DefaultPeriodDays = 30;

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Extension fields holding a date something ends on. An admin-defined type's own date field with one of these keys counts too.</summary>
    public static IReadOnlyList<(string Field, CmdbReminderEvents.ExpiryKind What)> Fields { get; } =
    [
        ("expires_on", CmdbReminderEvents.ExpiryKind.Item),
        ("warranty_expires_on", CmdbReminderEvents.ExpiryKind.Warranty),
        ("support_ends_on", CmdbReminderEvents.ExpiryKind.Support),
    ];

    // Dates are stored as ISO text, so they compare in date order as text.
    private static readonly string AnyDateInRange =
        "$ ? (" + string.Join(" || ", Fields.Select(f => $"(@.{f.Field} >= $from && @.{f.Field} <= $to)")) + ")";

    /// <summary>Items still in use with a date that passed in the last week or comes within <paramref name="periodDays"/>.</summary>
    public static IQueryable<ConfigurationItem> Expiring(this IQueryable<ConfigurationItem> items, DateOnly today, int periodDays)
    {
        var range = new JsonObject
        {
            // What SQL Server goes by instead of the path; see JsonDocumentAccess.
            ["op"] = "range",
            ["keys"] = new JsonArray([.. Fields.Select(f => JsonValue.Create(f.Field))]),
            ["from"] = today.AddDays(-PassedDays).ToString(DateFormat, CultureInfo.InvariantCulture),
            ["to"] = today.AddDays(periodDays).ToString(DateFormat, CultureInfo.InvariantCulture),
        }.ToJsonString();
        var path = AnyDateInRange;
        return items.Where(i => i.Status != CiStatus.Retired && JsonbFunctions.PathExists(i.Ext, path, range));
    }

    public static DateOnly? ReadDate(JsonObject ext, string field) =>
        ext[field] is JsonValue value && value.TryGetValue<string>(out var text)
        && DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>The reminder a date calls for today, or null when it's too far off or passed too long ago.</summary>
    public static ExpiryStage? StageOf(DateOnly date, DateOnly today, int periodDays) => (date.DayNumber - today.DayNumber) switch
    {
        < -PassedDays => null,
        < 0 => ExpiryStage.Passed,
        var days when days > periodDays => null,
        <= ImminentDays => ExpiryStage.Imminent,
        _ => ExpiryStage.Upcoming,
    };
}
