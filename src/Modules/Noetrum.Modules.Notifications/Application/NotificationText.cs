using System.Text;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>What happened to an item someone watches.</summary>
/// <param name="StatusLabel">The new status, for status changes.</param>
internal sealed record WatchedChange(string EventType, string? StatusLabel);

/// <summary>Puts notifications and emails together from <see cref="NotificationWords"/>. Everything is plain text; nothing is ever rendered as HTML.</summary>
internal static class NotificationText
{
    /// <param name="actorName">Null when an automation rule did it.</param>
    public static string Summary(
        NotificationWords words, NotificationKind kind, ItemFacts item, string? actorName, string? groupName, bool publicNote, string? slaTimer = null, string? ruleName = null, string? approvalStatus = null, WatchedChange? watched = null)
    {
        var actor = actorName ?? words.Automation;
        var summary = kind switch
        {
            NotificationKind.ApprovalRequested => words.ApprovalRequested(item.Number),
            NotificationKind.ApprovalReminder => words.ApprovalReminder(item.Number),
            NotificationKind.ApprovalCompleted => approvalStatus switch
            {
                "Approved" => words.Approved(item.Number),
                "Rejected" => words.Rejected(item.Number, actor),
                "Expired" => words.ApprovalExpired(item.Number),
                _ => words.ApprovalSuperseded(item.Number),
            },
            NotificationKind.Automation => OneLine(words.RuleRan(item.Number, ruleName ?? words.Automation)),
            NotificationKind.Received => words.Received(item.Number),
            NotificationKind.AssignedToYou => words.AssignedToYou(item.Number),
            NotificationKind.AssignedToGroup => words.AssignedToGroup(item.Number, groupName ?? words.UnnamedGroup),
            NotificationKind.Replied => words.Replied(item.Number, actor),
            NotificationKind.NoteAdded => words.NoteAdded(item.Number, actor, publicNote),
            NotificationKind.FileAdded => words.FilesAdded(item.Number, actor, publicNote),
            NotificationKind.Watching when watched is { } change => change.EventType switch
            {
                WorkItemEvents.WatcherAdded => words.MadeWatcher(item.Number, actor),
                WorkItemEvents.AttachmentAdded => words.FilesAdded(item.Number, actor, publicNote),
                WorkItemEvents.NoteAdded => words.NoteAdded(item.Number, actor, publicNote),
                _ when change.StatusLabel is { } label => OneLine(words.NewStatus(item.Number, words.Status(label))),
                _ => words.StatusChanged(item.Number),
            },
            NotificationKind.Resolved => words.Resolved(item.Number),
            NotificationKind.SlaWarning => words.SlaWarning(item.Number, slaTimer),
            NotificationKind.SlaBreached => words.SlaBreached(item.Number, slaTimer),
            _ => words.Updated(item.Number),
        };
        // Names can be long, and other languages need more words around them than English.
        return Truncate(summary, Notification.SummaryMaxLength);
    }

    /// <summary>To someone with messages they haven't seen, or a watcher.</summary>
    public static string ChatEnded(NotificationWords words, NotificationKind kind, ItemFacts item, string reason) => kind switch
    {
        NotificationKind.Replied => words.NewChatMessages(item.Number),
        NotificationKind.NoteAdded when reason == "Unanswered" => words.ChatUnanswered(item.Number),
        NotificationKind.NoteAdded => words.ChatUnseen(item.Number),
        _ => words.ChatEnded(item.Number),
    };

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

    public static string EmailBody(NotificationWords words, Notification notification, Uri appBaseUrl, string? fullNote)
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
            .Append(words.OpenIt).Append(' ').AppendLine(link.ToString())
            .AppendLine();
        if (notification.Kind == NotificationKind.Watching)
        {
            body.AppendLine(words.WhyWatching).AppendLine();
        }

        body
            .AppendLine("-- ")
            .AppendLine(words.Footer);
        return Truncate(body.ToString(), Domain.EmailMessage.BodyMaxLength);
    }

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
