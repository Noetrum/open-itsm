using System.Text;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>What happened to an item someone watches.</summary>
/// <param name="StatusLabel">The new status, for status changes.</param>
internal sealed record WatchedChange(string EventType, string? StatusLabel);

/// <summary>The words of notifications and emails. Everything is plain text; nothing is ever rendered as HTML.</summary>
internal static class NotificationText
{
    /// <summary>Asked of requesters whose item was resolved, when they can rate it.</summary>
    public const string RatingRequest = "How did we do? You can rate how this was handled on its page.";

    public static string Summary(
        NotificationKind kind, ItemFacts item, string actorName, string? groupName, bool publicNote, string? slaTimer = null, string? ruleName = null, string? approvalStatus = null, WatchedChange? watched = null) => kind switch
        {
            NotificationKind.ApprovalRequested => $"{item.Number} needs your approval",
            NotificationKind.ApprovalReminder => $"{item.Number} is still waiting for your approval",
            NotificationKind.ApprovalCompleted => approvalStatus switch
            {
                "Approved" => $"{item.Number} was approved",
                "Rejected" => $"{actorName} rejected {item.Number}",
                "Expired" => $"The approval of {item.Number} expired without a decision; request it again",
                _ => $"The approval of {item.Number} was superseded by an edit; request it again",
            },
            NotificationKind.Automation => Truncate(OneLine($"{ruleName ?? "Automation"} on {item.Number}"), Notification.SummaryMaxLength),
            NotificationKind.Received => $"Your request {item.Number} was received",
            NotificationKind.AssignedToYou => $"{item.Number} was assigned to you",
            NotificationKind.AssignedToGroup => $"{item.Number} is waiting in the {groupName ?? "group"} queue",
            NotificationKind.Replied => $"{actorName} replied on {item.Number}",
            NotificationKind.NoteAdded => publicNote ? $"{actorName} added a note to {item.Number}" : $"{actorName} added an internal note to {item.Number}",
            NotificationKind.FileAdded => FileAdded(item, actorName, publicNote),
            NotificationKind.Watching when watched is { } change => change.EventType switch
            {
                WorkItemEvents.WatcherAdded => $"{actorName} made you a watcher of {item.Number}",
                WorkItemEvents.AttachmentAdded => FileAdded(item, actorName, publicNote),
                WorkItemEvents.NoteAdded => Summary(NotificationKind.NoteAdded, item, actorName, groupName, publicNote),
                _ when change.StatusLabel is { } label => Truncate(OneLine($"{item.Number} is now {label}"), Notification.SummaryMaxLength),
                _ => $"The status of {item.Number} changed",
            },
            NotificationKind.Resolved => $"{item.Number} was resolved",
            NotificationKind.SlaWarning => $"{item.Number} is close to its {TargetName(slaTimer)} target",
            NotificationKind.SlaBreached => $"{item.Number} missed its {TargetName(slaTimer)} target",
            _ => $"{item.Number} was updated",
        };

    /// <summary>To someone with messages they haven't seen, or a watcher.</summary>
    public static string ChatEnded(NotificationKind kind, ItemFacts item, string reason) => kind switch
    {
        NotificationKind.Replied => $"You have new chat messages on {item.Number}",
        NotificationKind.NoteAdded when reason == "Unanswered" => $"Nobody answered a chat on {item.Number}",
        NotificationKind.NoteAdded => $"{item.Number} has chat messages nobody has seen",
        _ => $"A chat on {item.Number} ended",
    };

    private static string FileAdded(ItemFacts item, string actorName, bool isPublic) =>
        isPublic ? $"{actorName} added files to {item.Number}" : $"{actorName} added internal files to {item.Number}";

    /// <summary>The start of a public note, cut at a word where possible.</summary>
    public static string Excerpt(string body)
    {
        var text = OneLine(body);
        if (text.Length <= Notification.ExcerptMaxLength)
        {
            return text;
        }

        var cut = text.LastIndexOf(' ', Notification.ExcerptMaxLength - 1);
        return string.Concat(text.AsSpan(0, cut > Notification.ExcerptMaxLength / 2 ? cut : Notification.ExcerptMaxLength - 1), "…");
    }

    /// <summary>Subjects can't hold line breaks or control characters (they'd let text inject mail headers).</summary>
    public static string Subject(Notification notification) =>
        Truncate(OneLine(notification.WorkItemNumber.Length == 0 ? notification.Summary : $"[{notification.WorkItemNumber}] {notification.Summary}"), Domain.EmailMessage.SubjectMaxLength);

    public static string EmailBody(Notification notification, Uri appBaseUrl, string? fullNote)
    {
        // Approvers may not be able to open the change itself; the Approvals page shows what they need.
        var link = new Uri(appBaseUrl, notification.Kind switch
        {
            NotificationKind.ApprovalRequested or NotificationKind.ApprovalReminder => "approvals",
            NotificationKind.ItemsExpiring => notification.ConfigurationItemId is { } item ? $"cmdb/{item:D}" : "cmdb?expiring=true",
            _ => $"work-items/{notification.WorkItemId:D}",
        });
        var body = new StringBuilder()
            .AppendLine(notification.Summary);
        if (notification.WorkItemNumber.Length > 0)
        {
            body.AppendLine().Append(notification.WorkItemNumber).Append(": ").AppendLine(notification.ItemTitle);
        }

        if (fullNote is not null)
        {
            body.AppendLine().AppendLine(Truncate(fullNote, Domain.EmailMessage.BodyMaxLength / 2));
        }

        body.AppendLine()
            .Append("Open it: ").AppendLine(link.ToString())
            .AppendLine();
        if (notification.Kind == NotificationKind.Watching)
        {
            body.AppendLine("You get this because you watch this ticket. You can stop on its page.").AppendLine();
        }

        body
            .AppendLine("-- ")
            .AppendLine("This is an automatic message from Noetrum. Choose which emails you get in your notification settings.");
        return Truncate(body.ToString(), Domain.EmailMessage.BodyMaxLength);
    }

    private static string TargetName(string? slaTimer) => slaTimer switch
    {
        "Response" => "response",
        "Resolution" => "resolution",
        _ => "SLA",
    };

    public static string Truncate(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");

    public static string OneLine(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
