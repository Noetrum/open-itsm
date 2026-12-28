using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Automation.Contracts;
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
    IDirectory directory,
    NotificationDelivery delivery,
    ILogger<NotificationOutboxHandler> logger) : IOutboxHandler
{
    private static readonly HashSet<string> Handled = new(StringComparer.Ordinal)
    {
        WorkItemEvents.Created, WorkItemEvents.Updated, WorkItemEvents.StateChanged, WorkItemEvents.NoteAdded,
        SlaEvents.Warning, SlaEvents.Breached, AutomationEvents.Notify,
        WorkItemEvents.ApprovalRequested, WorkItemEvents.ApprovalDecided, WorkItemEvents.ApprovalCompleted, WorkItemEvents.ApprovalReminder,
    };

    public bool CanHandle(string eventType) => Handled.Contains(eventType);

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!TryRead(message, out var workItemId, out var evt, out var noteId))
        {
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        if (await workItems.GetAsync(workItemId, cancellationToken) is not { } snapshot)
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
        var plan = NotificationPlanner.Plan(evt, item);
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

        // Text shown with the notification: a public note's words, or an automation rule's message. Internal notes never.
        var shownText = publicNote ? evt.Note!.Body : evt.Automation?.Message;
        await delivery.DeliverAsync(
            message,
            planned,
            evt.ActorId,
            (id, recipient, actorName, now) => new Notification(id, recipient.RecipientId, recipient.Kind, item.Id, item.Number,
                NotificationText.Summary(recipient.Kind, item, byRule ? "Automation" : actorName, groupName, publicNote, evt.SlaTimer, evt.Automation?.RuleName, evt.Approval?.Status),
                NotificationText.Truncate(item.Title, Notification.ItemTitleMaxLength),
                shownText is null ? null : NotificationText.Excerpt(shownText),
                message.Id, now),
            shownText,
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

    private static bool TryRead(OutboxMessage message, out Guid workItemId, out EventFacts evt, out Guid? noteId)
    {
        workItemId = Guid.Empty;
        evt = null!;
        noteId = null;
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
        var category = payload["stateCategory"] is JsonValue c && c.TryGetValue<string>(out var text) ? text : null;
        var timer = payload["timer"] is JsonValue t && t.TryGetValue<string>(out var timerText) ? timerText : null;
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

        evt = new EventFacts(message.Type, actor, changed, category, Note: null, timer, notice, approval);
        return true;
    }

    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    private static Guid? ReadGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "Skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);
}
