namespace Noetrum.SharedKernel.Outbox;

/// <summary>
/// An event written in the same transaction as the change that produced it, then dispatched
/// asynchronously (notifications, automation, webhooks). Guarantees at-least-once delivery.
/// </summary>
public sealed class OutboxMessage
{
    public OutboxMessage(Guid id, string type, string payload, DateTimeOffset occurredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);

        Id = id;
        Type = type;
        Payload = payload;
        OccurredAt = occurredAt;
    }

    public Guid Id { get; private init; }

    /// <summary>Event type name from the public event catalog, e.g. <c>workitem.created</c>.</summary>
    public string Type { get; private init; }

    /// <summary>JSON payload.</summary>
    public string Payload { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Earliest time the dispatcher should try again after a failure.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    public bool IsProcessed => ProcessedAt is not null;

    public void MarkProcessed(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        Attempts++;
        ProcessedAt = timeProvider.GetUtcNow();
        LastError = null;
        NextAttemptAt = null;
    }

    /// <summary>Records a failed attempt and schedules a retry with exponential backoff (capped).</summary>
    public void MarkFailed(string error, TimeProvider timeProvider, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Attempts++;
        LastError = error;

        var factor = Math.Pow(2, Math.Min(Attempts - 1, 30));
        var delay = TimeSpan.FromTicks((long)Math.Min(baseDelay.Ticks * factor, maxDelay.Ticks));
        NextAttemptAt = timeProvider.GetUtcNow() + delay;
    }
}
