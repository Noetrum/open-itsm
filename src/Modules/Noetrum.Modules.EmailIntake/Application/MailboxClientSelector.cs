namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>Reads each mailbox with the client its settings call for.</summary>
internal sealed class MailboxClientSelector(GraphMailboxClient graph, ImapMailboxClient imap) : IMailboxClient
{
    public Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken) =>
        For(mailbox).FetchUnreadAsync(mailbox, max, cancellationToken);

    public IAsyncEnumerable<MailboxFile> ReadFilesAsync(MailboxOptions mailbox, string providerId, int maxBytes, CancellationToken cancellationToken) =>
        For(mailbox).ReadFilesAsync(mailbox, providerId, maxBytes, cancellationToken);

    public Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken) =>
        For(mailbox).MarkReadAsync(mailbox, providerId, cancellationToken);

    private IMailboxClient For(MailboxOptions mailbox)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        return mailbox.Imap is null ? graph : imap;
    }
}
