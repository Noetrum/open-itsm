using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;
using Npgsql;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>
/// Turns work item events into in-app notifications and, when email is configured, queued emails. Runs from the
/// outbox (at least once); the unique (event, recipient, kind) index makes a repeat harmless. Only active people
/// are notified, never integrations.
/// </summary>
internal sealed partial class NotificationOutboxHandler(
    NotificationsDbContext db,
    IWorkItemReader workItems,
    IContactDirectory contacts,
    IDirectory directory,
    IOptionsMonitor<NotificationsOptions> options,
    TimeProvider timeProvider,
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
        db.ChangeTracker.Clear();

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

        if (planned.Count == 0)
        {
            return;
        }

        var already = (await db.Notifications.AsNoTracking()
            .Where(n => n.SourceEventId == message.Id)
            .Select(n => n.RecipientId)
            .ToListAsync(cancellationToken)).ToHashSet();
        planned.RemoveAll(p => already.Contains(p.RecipientId));

        var people = await contacts.GetContactsAsync([.. planned.Select(p => p.RecipientId), .. evt.ActorId is { } a ? [a] : Array.Empty<Guid>()], cancellationToken);
        planned.RemoveAll(p => !people.TryGetValue(p.RecipientId, out var c) || !c.IsActive || c.Kind != PersonKind.Person);
        if (planned.Count == 0)
        {
            return;
        }

        var actorName = note?.AuthorRule is not null ? "Automation"
            : evt.ActorId is { } actor && people.TryGetValue(actor, out var who) ? who.DisplayName
            : "Someone";
        var publicNote = evt.Note?.IsPublic == true;

        // Text shown with the notification: a public note's words, or an automation rule's message. Internal notes never.
        var shownText = publicNote ? evt.Note!.Body : evt.Automation?.Message;
        var settings = options.CurrentValue.Email;
        var muted = settings.Enabled ? await MutedAsync([.. planned.Select(p => p.RecipientId)], cancellationToken) : [];
        var now = timeProvider.GetUtcNow();
        var emails = 0;
        foreach (var (recipient, kind) in planned)
        {
            var notification = new Notification(OrderedIds.Next(now), recipient, kind, item.Id, item.Number,
                NotificationText.Summary(kind, item, actorName, groupName, publicNote, evt.SlaTimer, evt.Automation?.RuleName, evt.Approval?.Status),
                NotificationText.Truncate(item.Title, Notification.ItemTitleMaxLength),
                shownText is null ? null : NotificationText.Excerpt(shownText),
                message.Id, now);
            db.Notifications.Add(notification);

            if (settings.Enabled && settings.AppBaseUrl is { } baseUrl && people[recipient].Email is { Length: > 0 } address
                && !(muted.TryGetValue(recipient, out var kinds) && kinds.Contains(kind)))
            {
                db.Emails.Add(new EmailMessage(OrderedIds.Next(now), notification.Id, recipient, address,
                    NotificationText.Subject(notification), NotificationText.EmailBody(notification, baseUrl, shownText), now));
                emails++;
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another dispatcher handled the same event at the same moment; its notifications stand.
            LogRaced(logger, message.Id);
            return;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        LogNotified(logger, message.Id, message.Type, planned.Count, emails);
    }

    private async Task AddGroupAsync(List<PlannedNotification> planned, Guid groupId, NotificationKind kind, Guid? actorId, CancellationToken cancellationToken)
    {
        var max = options.CurrentValue.MaxGroupRecipients;
        var members = await contacts.GetActiveMemberIdsAsync(groupId, max + 1, cancellationToken);
        if (members.Count > max)
        {
            LogGroupTooLarge(logger, groupId, max);
            return;
        }

        foreach (var member in members.Where(m => m != actorId && planned.TrueForAll(p => p.RecipientId != m)))
        {
            planned.Add(new PlannedNotification(member, kind));
        }
    }

    private async Task<Dictionary<Guid, List<NotificationKind>>> MutedAsync(List<Guid> people, CancellationToken cancellationToken) =>
        await db.Preferences.AsNoTracking()
            .Where(p => people.Contains(p.PersonId))
            .ToDictionaryAsync(p => p.PersonId, p => p.MutedEmailKinds, cancellationToken);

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

    [LoggerMessage(EventId = 8000, Level = LogLevel.Information, Message = "Event {EventId} ({EventType}) notified {Count} people and queued {Emails} emails")]
    private static partial void LogNotified(ILogger logger, Guid eventId, string eventType, int count, int emails);

    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "Skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);

    [LoggerMessage(EventId = 8002, Level = LogLevel.Warning, Message = "Group {GroupId} has more than {Max} active members, so its members weren't notified individually")]
    private static partial void LogGroupTooLarge(ILogger logger, Guid groupId, int max);

    [LoggerMessage(EventId = 8003, Level = LogLevel.Information, Message = "Event {EventId} was notified concurrently by another dispatcher")]
    private static partial void LogRaced(ILogger logger, Guid eventId);
}
