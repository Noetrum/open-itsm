namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>A message as a mailbox hands it over, whatever the protocol.</summary>
/// <param name="ProviderId">The mailbox's own immutable id for the message: used to mark it read and as its key.</param>
/// <param name="Headers">Internet headers in the order they appear, topmost (most recently added) first.</param>
/// <param name="Body">Plain text.</param>
/// <param name="TooLarge">The body and headers were over the size limit and weren't read; such messages are refused.</param>
public sealed record MailboxMessage(
    string ProviderId,
    string? InternetMessageId,
    string? From,
    string Subject,
    string Body,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    DateTimeOffset ReceivedAt,
    bool TooLarge = false);

/// <summary>Reads a mailbox. Implementations: Microsoft Graph and IMAP, chosen per mailbox by <see cref="MailboxClientSelector"/>.</summary>
public interface IMailboxClient
{
    /// <summary>Unread messages, oldest first, at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken);

    Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken);
}
