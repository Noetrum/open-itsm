namespace Noetrum.Modules.Notifications.Domain;

public enum EmailStatus
{
    Pending = 0,
    Sent = 1,

    /// <summary>Gave up after the last attempt, or the server rejected it for good.</summary>
    Failed = 2,
}

/// <summary>
/// An email waiting to be sent, or the record of one that was. Claimed by the delivery worker with a lease, so
/// several instances can share the queue. Pruned after the retention period, since it holds an address.
/// </summary>
public sealed class EmailMessage
{
    public const int AddressMaxLength = 320;
    public const int SubjectMaxLength = 300;
    public const int BodyMaxLength = 20_000;
    public const int ErrorMaxLength = 1000;

    public EmailMessage(Guid id, Guid notificationId, Guid recipientId, string toAddress, string subject, string body, DateTimeOffset createdAt)
    {
        Id = id;
        NotificationId = notificationId;
        RecipientId = recipientId;
        ToAddress = toAddress;
        Subject = subject;
        Body = body;
        CreatedAt = createdAt;
        NextAttemptAt = createdAt;
    }

    public Guid Id { get; private init; }

    public Guid NotificationId { get; private init; }

    public Guid RecipientId { get; private init; }

    public string ToAddress { get; private init; }

    public string Subject { get; private init; }

    public string Body { get; private init; }

    public EmailStatus Status { get; private set; }

    public int Attempts { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? LeasedUntil { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset? SentAt { get; private set; }

    public void Lease(DateTimeOffset until) => LeasedUntil = until;

    public void Sent(DateTimeOffset now)
    {
        Status = EmailStatus.Sent;
        Attempts++;
        SentAt = now;
        LeasedUntil = null;
        LastError = null;
    }

    /// <param name="retryAt">When to try again; <c>null</c> to give up.</param>
    public void Failed(string error, DateTimeOffset? retryAt)
    {
        Attempts++;
        LastError = error.Length <= ErrorMaxLength ? error : error[..ErrorMaxLength];
        LeasedUntil = null;
        if (retryAt is { } next)
        {
            NextAttemptAt = next;
        }
        else
        {
            Status = EmailStatus.Failed;
        }
    }
}
