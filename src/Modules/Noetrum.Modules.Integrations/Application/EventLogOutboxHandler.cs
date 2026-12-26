using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Records each public event for the feed and queues a delivery for every webhook that wants it. Runs from
/// the outbox, so it's at least once: recording and queueing are idempotent (the event id is the message id,
/// and a webhook gets at most one delivery per event). Webhooks are only queued for enabled clients that
/// hold <c>events.read</c>.
/// </summary>
internal sealed partial class EventLogOutboxHandler(
    IntegrationsDbContext db,
    JsonLogicEvaluator evaluator,
    TimeProvider timeProvider,
    ILogger<EventLogOutboxHandler> logger) : IOutboxHandler
{
    public bool CanHandle(string eventType) => PublicEvents.IsPublic(eventType);

    /// <summary>Enabled clients holding events.read and whatever else the event type needs (cmdb.read for ci.* events).</summary>
    private IQueryable<IntegrationClient> EntitledClients(string eventType)
    {
        var clients = db.Clients.Where(c => c.IsEnabled && c.Permissions.Contains(CorePermissions.EventsRead));
        return PublicEvents.RequiredPermission(eventType) is { } required ? clients.Where(c => c.Permissions.Contains(required)) : clients;
    }

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The outbox reuses one scope per batch; start from a clean slate so one message can't leak into the next.
        db.ChangeTracker.Clear();
        var now = timeProvider.GetUtcNow();
        if (PublicEvents.From(message, now) is not { } evt)
        {
            // Not readable as a public event: skipping is safe, retrying would never help.
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        if (!await db.Events.AnyAsync(e => e.Id == evt.Id, cancellationToken))
        {
            db.Events.Add(evt);
        }

        var webhooks = db.Webhooks.AsNoTracking().Where(w => w.IsEnabled && w.EventTypes.Contains(evt.Type));
        if (PublicEvents.TargetWebhook(message) is { } target)
        {
            webhooks = webhooks.Where(w => w.Id == target);
        }

        var subscriptions = await webhooks
            .Join(EntitledClients(evt.Type), w => w.IntegrationClientId, c => c.Id, (w, c) => new { w.Id, w.Condition })
            .ToListAsync(cancellationToken);
        var queued = (await db.WebhookDeliveries.AsNoTracking()
            .Where(d => d.EventId == evt.Id)
            .Select(d => d.SubscriptionId)
            .ToListAsync(cancellationToken)).ToHashSet();

        var context = new EvaluationContext(new JsonObject { ["type"] = evt.Type, ["subject"] = evt.Subject, ["data"] = evt.Data.DeepClone() });
        var count = 0;
        foreach (var subscription in subscriptions.Where(s => !queued.Contains(s.Id)))
        {
            if (!Matches(subscription.Id, subscription.Condition, context))
            {
                continue;
            }

            db.WebhookDeliveries.Add(new WebhookDelivery(OrderedIds.Next(now), subscription.Id, evt.Id, evt.Type, now));
            count++;
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        LogRecorded(logger, evt.Id, evt.Type, count);
    }

    private bool Matches(Guid subscriptionId, JsonObject? condition, EvaluationContext context)
    {
        if (condition is null)
        {
            return true;
        }

        try
        {
            return evaluator.IsTruthy(condition, context);
        }
        catch (JsonLogicException ex)
        {
            // Fail closed: a condition that can't be evaluated sends nothing.
            LogConditionFailed(logger, ex, subscriptionId);
            return false;
        }
    }

    [LoggerMessage(EventId = 7100, Level = LogLevel.Debug, Message = "Recorded event {EventId} ({EventType}); queued {Deliveries} webhook deliveries")]
    private static partial void LogRecorded(ILogger logger, Guid eventId, string eventType, int deliveries);

    [LoggerMessage(EventId = 7101, Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({EventType}) isn't a readable public event; not published")]
    private static partial void LogUnreadable(ILogger logger, Guid messageId, string eventType);

    [LoggerMessage(EventId = 7102, Level = LogLevel.Warning, Message = "Condition of webhook {WebhookId} failed to evaluate; not delivering")]
    private static partial void LogConditionFailed(ILogger logger, Exception exception, Guid webhookId);
}
