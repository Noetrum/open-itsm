using System.Text.Json;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>Tells whoever looks after configuration items that they expire soon: one notification for all of them.</summary>
internal sealed partial class ExpiryReminderOutboxHandler(NotificationDelivery delivery, ILogger<ExpiryReminderOutboxHandler> logger) : IOutboxHandler
{
    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    public bool CanHandle(string eventType) => eventType == CmdbReminderEvents.ItemsExpiring;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Read(message.Payload) is not { } reminder)
        {
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        IReadOnlyList<Guid> recipients = reminder switch
        {
            { PersonId: { } person } => [person],
            { GroupId: { } group } => await delivery.GroupMembersAsync(group, cancellationToken),
            _ => [],
        };
        await delivery.DeliverAsync(
            message,
            [.. recipients.Select(r => new PlannedNotification(r, NotificationKind.ItemsExpiring))],
            actorId: null,
            (words, id, planned, _, now) => Notification.AboutConfigurationItems(
                id, planned.RecipientId, planned.Kind,
                reminder.Count == 1 ? reminder.Dates[0].ItemId : null,
                ExpiryText.Summary(words, reminder),
                NotificationText.Truncate(ExpiryText.Names(reminder), Notification.ItemTitleMaxLength),
                reminder.Count == 1 ? null : NotificationText.Excerpt(string.Join("; ", ExpiryText.Lines(words, reminder))),
                message.Id, now),
            words => reminder.Count == 1 ? null : string.Join(Environment.NewLine, ExpiryText.Lines(words, reminder)),
            mergeRepeats: false,
            cancellationToken);
    }

    private static CmdbReminderEvents.ItemsExpiringPayload? Read(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<CmdbReminderEvents.ItemsExpiringPayload>(payload, PayloadJson) is { Dates.Count: > 0 } reminder ? reminder : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(EventId = 8010, Level = LogLevel.Warning, Message = "Skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);
}
