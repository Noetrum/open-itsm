namespace Noetrum.SharedKernel.Outbox;

/// <summary>
/// Reacts to outbox events (notifications, automation, webhooks). Delivery is at least once, so
/// handlers must be idempotent: the same message can arrive again after a crash or a failed sibling.
/// </summary>
public interface IOutboxHandler
{
    bool CanHandle(string eventType);

    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}
