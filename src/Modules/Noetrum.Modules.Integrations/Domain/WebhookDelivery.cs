namespace Noetrum.Modules.Integrations.Domain;

/// <summary>Extensible: clients should treat unknown values as "not finished".</summary>
public enum WebhookDeliveryStatus
{
    Pending = 0,
    Succeeded = 1,

    /// <summary>Failed every attempt; kept for an operator to inspect and redeliver.</summary>
    DeadLettered = 2,
}

/// <summary>One event for one subscription. Its id is sent as <c>webhook-id</c>, the same on every retry, so receivers can de-duplicate.</summary>
public sealed class WebhookDelivery(Guid id, Guid subscriptionId, Guid eventId, string eventType, DateTimeOffset createdAt)
{
    public const int MaxErrorLength = 1000;

    public Guid Id { get; private init; } = id;

    public Guid SubscriptionId { get; private init; } = subscriptionId;

    public Guid EventId { get; private init; } = eventId;

    public string EventType { get; private init; } = eventType;

    public WebhookDeliveryStatus Status { get; private set; } = WebhookDeliveryStatus.Pending;

    public int Attempts { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; } = createdAt;

    /// <summary>Set while a worker is sending it, so other instances leave it alone.</summary>
    public DateTimeOffset? LeasedUntil { get; private set; }

    public int? LastStatusCode { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public DateTimeOffset? LastAttemptAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public void Lease(DateTimeOffset until) => LeasedUntil = until;

    public void Succeeded(int statusCode, DateTimeOffset now)
    {
        Attempts++;
        Status = WebhookDeliveryStatus.Succeeded;
        LastStatusCode = statusCode;
        LastError = null;
        LastAttemptAt = DeliveredAt = now;
        LeasedUntil = null;
    }

    public void Failed(int? statusCode, string error, DateTimeOffset now, DateTimeOffset? retryAt)
    {
        Attempts++;
        LastStatusCode = statusCode;
        LastError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
        LastAttemptAt = now;
        LeasedUntil = null;
        if (retryAt is { } next)
        {
            NextAttemptAt = next;
        }
        else
        {
            Status = WebhookDeliveryStatus.DeadLettered;
        }
    }

    /// <summary>Sends it again from scratch, e.g. after the receiver was fixed.</summary>
    public void Redeliver(DateTimeOffset now)
    {
        Status = WebhookDeliveryStatus.Pending;
        Attempts = 0;
        NextAttemptAt = now;
        LeasedUntil = null;
        DeliveredAt = null;
    }

    /// <summary>A subscription that's disabled, deleted or no longer entitled stops being retried.</summary>
    public void Abandon(string reason, DateTimeOffset now) => Failed(null, reason, now, retryAt: null);
}
