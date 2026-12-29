using MailKit.Net.Imap;
using MailKit.Security;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>Opens the connection to an IMAP server. Separate so tests can connect to a server in memory.</summary>
internal interface IImapConnector
{
    Task ConnectAsync(ImapClient client, ImapMailboxOptions settings, CancellationToken cancellationToken);
}

/// <summary>Connects with TLS only; the server's certificate must be valid for its host name.</summary>
internal sealed class ImapConnector : IImapConnector
{
    public Task ConnectAsync(ImapClient client, ImapMailboxOptions settings, CancellationToken cancellationToken) =>
        client.ConnectAsync(settings.Host, settings.Port, Encryption(settings.Security), cancellationToken);

    // Never Auto or StartTlsWhenAvailable: those carry on unencrypted when the server (or someone in between) offers no TLS.
    internal static SecureSocketOptions Encryption(ImapSecurity security) => security switch
    {
        ImapSecurity.Tls => SecureSocketOptions.SslOnConnect,
        ImapSecurity.StartTls => SecureSocketOptions.StartTls,
        _ => throw new ArgumentOutOfRangeException(nameof(security), security, "Unknown IMAP security."),
    };
}
