namespace Noetrum.Modules.EmailIntake.Domain;

/// <summary>What became of a message. Clients must tolerate values added later.</summary>
public enum IntakeOutcome
{
    /// <summary>A new work item was raised.</summary>
    Created = 0,

    /// <summary>Added as the requester's reply to an existing item.</summary>
    Replied = 1,

    /// <summary>Deliberately skipped: an auto-reply, bulk mail, our own mail or a sender over the hourly limit.</summary>
    Ignored = 2,

    /// <summary>Refused: unverified or unknown sender, or the item couldn't be raised or replied to.</summary>
    Rejected = 3,

    /// <summary>Processing kept failing (for example malformed content), so the message was set aside and marked read.</summary>
    Failed = 4,
}

/// <summary>
/// One processed message. The (mailbox, message key) pair is unique, so a message is handled once even if marking it
/// read in the mailbox fails and it's fetched again.
/// </summary>
public sealed class InboundMessage(Guid id, string mailboxKey, string messageKey, string? sender, Guid? personId, string subject, IntakeOutcome outcome,
    string? reason, Guid? workItemId, DateTimeOffset receivedAt, DateTimeOffset processedAt)
{
    public const int MessageKeyLength = 64;
    public const int SenderMaxLength = 320;
    public const int SubjectMaxLength = 200;
    public const int ReasonMaxLength = 500;

    public Guid Id { get; private init; } = id;

    public string MailboxKey { get; private init; } = mailboxKey;

    /// <summary>SHA-256 (hex) of the mailbox's immutable id for the message.</summary>
    public string MessageKey { get; private init; } = messageKey;

    /// <summary>The From address, lowercased; null when there was none.</summary>
    public string? Sender { get; private init; } = sender;

    /// <summary>The person the sender was matched to, once verified. The hourly limit counts by person.</summary>
    public Guid? PersonId { get; private init; } = personId;

    public string Subject { get; private init; } = subject;

    public IntakeOutcome Outcome { get; private init; } = outcome;

    public string? Reason { get; private init; } = reason;

    public Guid? WorkItemId { get; private init; } = workItemId;

    public DateTimeOffset ReceivedAt { get; private init; } = receivedAt;

    public DateTimeOffset ProcessedAt { get; private init; } = processedAt;
}
