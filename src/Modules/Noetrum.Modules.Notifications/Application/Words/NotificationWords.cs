using System.Diagnostics.CodeAnalysis;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application.Words;

/// <summary>
/// The text of notifications and emails in one language. Abstract members rather than a resource file, so a text that's missing in
/// a language doesn't compile. Uses the same terms as the web app's <c>web/src/i18n/</c>. Nothing relies on the server's culture data.
/// </summary>
internal abstract class NotificationWords
{
    public static NotificationWords English { get; } = new EnglishWords();

    private static readonly Dictionary<string, NotificationWords> ByLanguage = new(StringComparer.Ordinal)
    {
        ["en"] = English,
        ["es"] = new SpanishWords(),
        ["de"] = new GermanWords(),
        ["fr"] = new FrenchWords(),
    };

    public static IReadOnlyCollection<string> Languages => ByLanguage.Keys;

    public static bool IsKnown([NotNullWhen(true)] string? language) => language is not null && ByLanguage.ContainsKey(language);

    /// <summary>English when the person's language isn't known.</summary>
    public static NotificationWords For(string? language) => language is not null && ByLanguage.TryGetValue(language, out var words) ? words : English;

    /// <summary>In place of the name of whoever did something.</summary>
    public abstract string Someone { get; }

    public abstract string Automation { get; }

    /// <summary>In place of a group's name.</summary>
    public abstract string UnnamedGroup { get; }

    public abstract string ApprovalRequested(string number);

    public abstract string ApprovalReminder(string number);

    public abstract string Approved(string number);

    public abstract string Rejected(string number, string actor);

    public abstract string ApprovalExpired(string number);

    public abstract string ApprovalSuperseded(string number);

    public abstract string RuleRan(string number, string rule);

    public abstract string Received(string number);

    public abstract string AssignedToYou(string number);

    public abstract string AssignedToGroup(string number, string group);

    public abstract string Replied(string number, string actor);

    public abstract string NoteAdded(string number, string actor, bool isPublic);

    public abstract string FilesAdded(string number, string actor, bool isPublic);

    public abstract string MadeWatcher(string number, string actor);

    public abstract string NewStatus(string number, string status);

    public abstract string StatusChanged(string number);

    public abstract string Resolved(string number);

    /// <param name="timer">The SLA timer: Response, Resolution, or one this version doesn't know.</param>
    public abstract string SlaWarning(string number, string? timer);

    public abstract string SlaBreached(string number, string? timer);

    public abstract string Updated(string number);

    public abstract string NewChatMessages(string number);

    public abstract string ChatUnanswered(string number);

    public abstract string ChatUnseen(string number);

    public abstract string ChatEnded(string number);

    /// <summary>Asked of requesters whose item was resolved, when they can rate it.</summary>
    public abstract string RatingRequest { get; }

    /// <summary>Comes before the link in an email.</summary>
    public abstract string OpenIt { get; }

    public abstract string WhyWatching { get; }

    public abstract string Footer { get; }

    /// <summary>What follows an item's name, such as "expires on 3 Jan 2027".</summary>
    public abstract string Expiry(ExpiryKind what, bool hasPassed, DateOnly on);

    /// <summary>About several dates, of which some have passed, some are coming up, or both.</summary>
    public abstract string ExpiryDates(int count, bool passed, bool upcoming);

    public abstract string AndMore(int count);

    /// <summary>A status as people see it: translated while it has the name the product ships with, and otherwise as the administrator wrote it.</summary>
    public string Status(string label) => ShippedStatuses.GetValueOrDefault(label, label);

    /// <summary>By their English names. The same as in the web app, which a test checks.</summary>
    protected internal abstract IReadOnlyDictionary<string, string> ShippedStatuses { get; }
}
