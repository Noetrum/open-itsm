using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>
/// Turns work item events into in-app notifications and, when email is configured, queued emails (see
/// <see cref="NotificationDelivery"/>). Runs from the outbox, at least once.
/// </summary>
internal sealed partial class NotificationOutboxHandler(
    IWorkItemReader workItems,
    IWorkItemWatchers watchers,
    IWorkItemSurveys surveys,
    ITypeSchemaService schemas,
    IDirectory directory,
    NotificationDelivery delivery,
    ILogger<NotificationOutboxHandler> logger) : IOutboxHandler
{
    private static readonly HashSet<string> Handled = new(StringComparer.Ordinal)
    {
        WorkItemEvents.Created, WorkItemEvents.Updated, WorkItemEvents.StateChanged, WorkItemEvents.NoteAdded,
        WorkItemEvents.AttachmentAdded, WorkItemEvents.WatcherAdded, WorkItemEvents.ChatEnded,
        SlaEvents.Warning, SlaEvents.Breached, AutomationEvents.Notify,
        WorkItemEvents.ApprovalRequested, WorkItemEvents.ApprovalDecided, WorkItemEvents.ApprovalCompleted, WorkItemEvents.ApprovalReminder,
    };

    /// <summary>Events that watchers may hear about.</summary>
    private static readonly HashSet<string> Watched = new(StringComparer.Ordinal)
    {
        WorkItemEvents.StateChanged, WorkItemEvents.NoteAdded, WorkItemEvents.AttachmentAdded, WorkItemEvents.WatcherAdded, WorkItemEvents.ChatEnded,
    };

    public bool CanHandle(string eventType) => Handled.Contains(eventType);

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!TryRead(message, out var workItemId, out var evt, out var noteId, out var toStatus))
        {
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        if (await workItems.GetAsync(workItemId, cancellationToken) is not { } snapshot)
        {
            return;
        }

        if (evt.Note is { InChat: true })
        {
            return;
        }

        NoteSnapshot? note = null;
        if (noteId is { } id)
        {
            note = await workItems.GetNoteAsync(id, cancellationToken);
            if (note is null)
            {
                return;
            }

            evt = evt with { Note = new NoteFacts(note.Id, note.Visibility == "Public", note.AuthorId, note.Body) };
        }

        var item = Facts(snapshot);
        var plan = NotificationPlanner.Plan(evt, item, Watched.Contains(evt.Type) ? await watchers.GetRecipientsAsync(item.Id, cancellationToken) : []);
        var planned = plan.People.ToList();
        string? groupName = null;
        if (item.GroupId is { } groupId)
        {
            groupName = (await directory.GetGroupsAsync([groupId], cancellationToken)).GetValueOrDefault(groupId)?.Name;
            if (plan.GroupKind is { } groupKind)
            {
                await AddGroupAsync(planned, groupId, groupKind, evt.ActorId, cancellationToken);
            }
        }

        var byRule = note?.AuthorRule is not null;
        var publicNote = evt.Note?.IsPublic == true;
        var statusLabel = toStatus is not null && planned.Exists(p => p.Kind == NotificationKind.Watching)
            ? (await schemas.GetLifecycleAsync(snapshot.TypeKey, cancellationToken))?.Find(toStatus)?.Label ?? toStatus
            : null;
        var watched = new WatchedChange(evt.Type, statusLabel);

        // Text shown with the notification: a public note's words, or an automation rule's message. Internal notes never.
        var shownText = publicNote ? evt.Note!.Body : evt.Automation?.Message;
        var asksForRating = planned.Exists(p => p.Kind == NotificationKind.Resolved) && await surveys.IsWaitingAsync(item.Id, cancellationToken);
        await delivery.DeliverAsync(
            message,
            planned,
            evt.ActorId,
            (words, id, recipient, actorName, now) => new Notification(id, recipient.RecipientId, recipient.Kind, item.Id, item.Number,
                evt.Chat is { } chat ? NotificationText.ChatEnded(words, recipient.Kind, item, chat.Reason) : NotificationText.Summary(words, recipient.Kind, item, byRule ? null : actorName, groupName, publicNote || evt.File?.IsPublic == true, evt.SlaTimer, evt.Automation?.RuleName, evt.Approval?.Status, watched),
                NotificationText.Truncate(item.Title, Notification.ItemTitleMaxLength),
                asksForRating && recipient.Kind == NotificationKind.Resolved ? words.RatingRequest
                    : shownText is null ? null : NotificationText.Excerpt(shownText),
                message.Id, now),
            _ => shownText,
            mergeRepeats: evt.File is not null,
            cancellationToken);
    }

    private async Task AddGroupAsync(List<PlannedNotification> planned, Guid groupId, NotificationKind kind, Guid? actorId, CancellationToken cancellationToken)
    {
        var members = await delivery.GroupMembersAsync(groupId, cancellationToken);
        foreach (var member in members.Where(m => m != actorId && planned.TrueForAll(p => p.RecipientId != m)))
        {
            planned.Add(new PlannedNotification(member, kind));
        }
    }

    private static ItemFacts Facts(WorkItemSnapshot snapshot)
    {
        var record = snapshot.Record;
        return new ItemFacts(
            snapshot.Id,
            record["number"]?.GetValue<string>() ?? snapshot.Id.ToString("D"),
            record["title"]?.GetValue<string>() ?? string.Empty,
            snapshot.RequesterId,
            ReadGuid(record["assigneeId"]),
            ReadGuid(record["assignmentGroupId"]),
            snapshot.IsFulfilmentTask);
    }

    private static bool TryRead(OutboxMessage message, out Guid workItemId, out EventFacts evt, out Guid? noteId, out string? toStatus)
    {
        workItemId = Guid.Empty;
        evt = null!;
        noteId = null;
        toStatus = null;
        JsonObject? payload;
        try
        {
            payload = JsonNode.Parse(message.Payload) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null || ReadGuid(payload["id"]) is not { } id)
        {
            return false;
        }

        workItemId = id;
        noteId = ReadGuid(payload["noteId"]);
        if (message.Type == WorkItemEvents.NoteAdded && noteId is null)
        {
            return false;
        }

        var changed = payload["changedFields"] is JsonArray fields
            ? fields.Select(f => f is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList()
            : [];
        var actor = message.Type == WorkItemEvents.NoteAdded ? ReadGuid(payload["authorId"]) : ReadGuid(payload["actorId"]);
        var category = ReadText(payload["stateCategory"]);
        var timer = ReadText(payload["timer"]);
        toStatus = message.Type == WorkItemEvents.StateChanged ? ReadText(payload["toStatus"]) : null;
        var file = message.Type == WorkItemEvents.AttachmentAdded
            ? new FileFacts(ReadText(payload["visibility"]) == "Public", payload["withMessage"] is JsonValue w && w.TryGetValue<bool>(out var withMessage) && withMessage)
            : null;
        // The rest of the note is read later; a chat's messages aren't announced one by one.
        var chatNote = message.Type == WorkItemEvents.NoteAdded && ReadGuid(payload["chatId"]) is not null ? new NoteFacts(noteId!.Value, IsPublic: true, actor, string.Empty, InChat: true) : null;
        var chat = message.Type == WorkItemEvents.ChatEnded ? new ChatFacts(ReadText(payload["reason"]) ?? string.Empty, ReadFlag(payload["unseenByRequester"]), ReadFlag(payload["unseenByTeam"])) : null;
        var newWatcher = message.Type == WorkItemEvents.WatcherAdded ? ReadGuid(payload["personId"]) : null;
        AutomationNotice? notice = null;
        if (message.Type == AutomationEvents.Notify)
        {
            try
            {
                var request = payload.Deserialize<AutomationEvents.NotifyPayload>(PayloadJson);
                if (request is null || string.IsNullOrWhiteSpace(request.Message) || request.Recipients is null)
                {
                    return false;
                }

                notice = new AutomationNotice(request.Recipients, request.Message, request.RuleName);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        ApprovalFacts? approval = null;
        if (message.Type is WorkItemEvents.ApprovalRequested or WorkItemEvents.ApprovalDecided or WorkItemEvents.ApprovalCompleted or WorkItemEvents.ApprovalReminder)
        {
            if (payload["status"] is not JsonValue s || !s.TryGetValue<string>(out var status))
            {
                return false;
            }

            var approvers = payload["approverIds"] is JsonArray ids ? ids.Select(ReadGuid).OfType<Guid>().ToList() : [];
            approval = new ApprovalFacts(status, approvers, ReadGuid(payload["requestedById"]));
        }

        evt = new EventFacts(message.Type, actor, changed, category, chatNote, timer, notice, approval, file, newWatcher, chat);
        return true;
    }

    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    private static bool ReadFlag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static string? ReadText(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static Guid? ReadGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "Skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);
}
