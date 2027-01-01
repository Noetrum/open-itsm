using System.Globalization;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application.Words;

internal sealed class EnglishWords : NotificationWords
{
    public override string Someone => "Someone";

    public override string Automation => "Automation";

    public override string UnnamedGroup => "group";

    public override string RatingRequest => "How did we do? You can rate how this was handled on its page.";

    public override string OpenIt => "Open it:";

    public override string WhyWatching => "You get this because you watch this ticket. You can stop on its page.";

    public override string Footer => "This is an automatic message from Noetrum. Choose which emails you get in your notification settings.";

    protected internal override IReadOnlyDictionary<string, string> ShippedStatuses { get; } = new Dictionary<string, string>();

    public override string ApprovalRequested(string number) => $"{number} needs your approval";

    public override string ApprovalReminder(string number) => $"{number} is still waiting for your approval";

    public override string Approved(string number) => $"{number} was approved";

    public override string Rejected(string number, string actor) => $"{actor} rejected {number}";

    public override string ApprovalExpired(string number) => $"The approval of {number} expired without a decision; request it again";

    public override string ApprovalSuperseded(string number) => $"The approval of {number} was superseded by an edit; request it again";

    public override string RuleRan(string number, string rule) => $"{rule} on {number}";

    public override string Received(string number) => $"Your request {number} was received";

    public override string AssignedToYou(string number) => $"{number} was assigned to you";

    public override string AssignedToGroup(string number, string group) => $"{number} is waiting in the {group} queue";

    public override string Replied(string number, string actor) => $"{actor} replied on {number}";

    public override string NoteAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} added a note to {number}" : $"{actor} added an internal note to {number}";

    public override string FilesAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} added files to {number}" : $"{actor} added internal files to {number}";

    public override string MadeWatcher(string number, string actor) => $"{actor} made you a watcher of {number}";

    public override string NewStatus(string number, string status) => $"{number} is now {status}";

    public override string StatusChanged(string number) => $"The status of {number} changed";

    public override string Resolved(string number) => $"{number} was resolved";

    public override string SlaWarning(string number, string? timer) => $"{number} is close to its {Target(timer)} target";

    public override string SlaBreached(string number, string? timer) => $"{number} missed its {Target(timer)} target";

    public override string Updated(string number) => $"{number} was updated";

    public override string NewChatMessages(string number) => $"You have new chat messages on {number}";

    public override string ChatUnanswered(string number) => $"Nobody answered a chat on {number}";

    public override string ChatUnseen(string number) => $"{number} has chat messages nobody has seen";

    public override string ChatEnded(string number) => $"A chat on {number} ended";

    public override string Expiry(ExpiryKind what, bool hasPassed, DateOnly on)
    {
        var verb = (what, hasPassed) switch
        {
            (ExpiryKind.Warranty, false) => "warranty ends",
            (ExpiryKind.Warranty, true) => "warranty ended",
            (ExpiryKind.Support, false) => "support ends",
            (ExpiryKind.Support, true) => "support ended",
            (_, false) => "expires",
            (_, true) => "expired",
        };
        return $"{verb} on {on.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
    }

    public override string ExpiryDates(int count, bool passed, bool upcoming)
    {
        var when = (passed, upcoming) switch
        {
            (true, true) => "have passed or are coming up",
            (true, false) => "have passed",
            _ => "are coming up",
        };
        return $"{count} expiry dates of configuration items you look after {when}";
    }

    public override string AndMore(int count) => $"and {count} more";

    private static string Target(string? timer) => timer switch
    {
        "Response" => "response",
        "Resolution" => "resolution",
        _ => "SLA",
    };
}
