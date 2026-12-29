using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Noetrum.Modules.EmailIntake;

/// <summary>Email to ticket: mailboxes to read, and how far to trust what arrives in them.</summary>
public sealed partial class EmailIntakeOptions
{
    public const string SectionName = "EmailIntake";

    /// <summary>Read the mailboxes. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Run the polling worker in this process.</summary>
    public bool RunWorker { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Messages read from each mailbox per poll.</summary>
    public int BatchSize { get; set; } = 25;

    /// <summary>New items plus replies one person may send per hour; more are ignored (stops floods and mail loops).</summary>
    public int MaxMessagesPerSenderPerHour { get; set; } = 20;

    /// <summary>
    /// Domains whose people may raise items by email, e.g. <c>example.com</c> (exact match; list subdomains too).
    /// Required: the sender is matched to a person by the email address your identity provider gives them, so
    /// list only domains for which the identity provider is the authority over that address.
    /// </summary>
    public List<string> AllowedSenderDomains { get; set; } = [];

    /// <summary>The log of processed messages (which holds sender addresses and subjects) is deleted after this.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Addresses never processed, such as the notification sender. The mailboxes themselves are always ignored.</summary>
    public List<string> IgnoreSenders { get; set; } = [];

    public SenderVerificationOptions SenderVerification { get; set; } = new();

    public List<MailboxOptions> Mailboxes { get; set; } = [];

    /// <summary>Whether any mailbox accepts forged senders.</summary>
    internal bool AllowsUnverifiedSenders =>
        SenderVerification.AllowUnverifiedSenders || Mailboxes.Exists(m => m.SenderVerification is { AllowUnverifiedSenders: true });

    internal bool IsValid() =>
        PollInterval >= TimeSpan.FromSeconds(5) && PollInterval <= TimeSpan.FromHours(1)
        && BatchSize is >= 1 and <= 100
        && MaxMessagesPerSenderPerHour is >= 1 and <= 1000
        && AllowedSenderDomains.TrueForAll(d => DomainPattern().IsMatch(d))
        && Retention >= TimeSpan.FromDays(1)
        && IgnoreSenders.TrueForAll(a => MailAddress.TryCreate(a, out _))
        && Mailboxes.Select(m => m.Key).Distinct(StringComparer.Ordinal).Count() == Mailboxes.Count
        && Mailboxes.Select(m => m.Address.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Mailboxes.Count
        && Mailboxes.TrueForAll(m => m.IsValid())
        && (!Enabled || (Mailboxes.Count > 0 && AllowedSenderDomains.Count > 0));

    [GeneratedRegex("^[a-z][a-z0-9_-]{1,62}$")]
    internal static partial Regex KeyPattern();

    [GeneratedRegex(@"^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$")]
    private static partial Regex DomainPattern();
}

/// <summary>
/// Email's From address is easy to forge, so a message only counts as coming from its sender when the receiving mail
/// system vouches for it. Every option is off by default; with none turned on, nothing is processed.
/// </summary>
public sealed class SenderVerificationOptions
{
    /// <summary>
    /// The authserv-id your receiving mail server writes in Authentication-Results. Only the first header with this id
    /// counts, so the server must add its header above any already in the message (they all do) and should remove
    /// incoming headers that claim its id.
    /// </summary>
    public string? AuthServId { get; set; }

    /// <summary>
    /// Trust the topmost Authentication-Results header. For Exchange Online, which always adds its own header (without
    /// an authserv-id) above any the sender wrote. Don't use it when another system receives your mail first.
    /// </summary>
    public bool UseTopmostHeader { get; set; }

    /// <summary>Also accept Microsoft 365 composite authentication (<c>compauth=pass</c>) when DMARC didn't pass.</summary>
    public bool AcceptCompositeAuthPass { get; set; }

    /// <summary>
    /// Accept mail Exchange marks as sent inside your organization (<c>X-MS-Exchange-Organization-AuthAs: Internal</c>).
    /// Exchange doesn't run DMARC on internal mail, and removes these headers from mail arriving from outside.
    /// </summary>
    public bool TrustExchangeInternal { get; set; }

    /// <summary>Trust the From address as it is. Only for development and testing: anyone could raise items as anyone.</summary>
    public bool AllowUnverifiedSenders { get; set; }
}

public sealed class MailboxOptions
{
    /// <summary>Short name used in logs and in the external id of items raised from this mailbox.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The mailbox address, e.g. <c>servicedesk@example.com</c>.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>The type of item new emails raise.</summary>
    public string DefaultTypeKey { get; set; } = "incident";

    /// <summary>Read the mailbox through Microsoft Graph. Set either this or <see cref="Imap"/>.</summary>
    public GraphMailboxOptions? Graph { get; set; }

    /// <summary>Read the mailbox over IMAP. Set either this or <see cref="Graph"/>.</summary>
    public ImapMailboxOptions? Imap { get; set; }

    /// <summary>
    /// How senders are verified for this mailbox, replacing <see cref="EmailIntakeOptions.SenderVerification"/> as a
    /// whole. Required for IMAP: headers that can be trusted from one mail system (such as Exchange Online's) can be
    /// written by anyone in mail that another system received.
    /// </summary>
    public SenderVerificationOptions? SenderVerification { get; set; }

    internal bool IsValid() =>
        EmailIntakeOptions.KeyPattern().IsMatch(Key)
        && MailAddress.TryCreate(Address, out _)
        && EmailIntakeOptions.KeyPattern().IsMatch(DefaultTypeKey)
        && (Graph, Imap) switch
        {
            ({ } graph, null) => graph.IsValid(),
            (null, { } imap) => imap.IsValid() && SenderVerification is not null,
            _ => false,
        };
}

/// <summary>A Microsoft 365 mailbox read through Microsoft Graph with an app registration (client credentials).</summary>
public sealed class GraphMailboxOptions
{
    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable, not in appsettings.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    public Uri Authority { get; set; } = new("https://login.microsoftonline.com/");

    public Uri BaseUrl { get; set; } = new("https://graph.microsoft.com/v1.0/");

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && IsBase(Authority) && IsBase(BaseUrl);

    // Relative URLs resolve against the last '/', so without a trailing slash "/v1.0" would be dropped.
    private static bool IsBase(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.AbsolutePath.EndsWith('/');
}

/// <summary>A mailbox read over IMAP with a user name and password, always encrypted.</summary>
public sealed class ImapMailboxOptions
{
    public string Host { get; set; } = string.Empty;

    /// <summary>Usually 993 for <see cref="ImapSecurity.Tls"/> and 143 for <see cref="ImapSecurity.StartTls"/>.</summary>
    public int Port { get; set; } = 993;

    public ImapSecurity Security { get; set; } = ImapSecurity.Tls;

    /// <summary>
    /// Refuse the server's certificate when it can't be confirmed that it wasn't revoked. Turn off only for a private
    /// certificate authority that publishes no revocation list; the certificate is still checked otherwise.
    /// </summary>
    public bool CheckCertificateRevocation { get; set; } = true;

    public string Username { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable, not in appsettings.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>The folder to read, as the server names it.</summary>
    public string Folder { get; set; } = "INBOX";

    internal bool IsValid() =>
        Uri.CheckHostName(Host) != UriHostNameType.Unknown
        && Port is >= 1 and <= 65_535
        && Enum.IsDefined(Security)
        && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password) && !string.IsNullOrWhiteSpace(Folder);
}

/// <summary>How an IMAP connection is encrypted. There is deliberately no unencrypted option.</summary>
public enum ImapSecurity
{
    /// <summary>TLS from the start.</summary>
    Tls = 0,

    /// <summary>Upgrade with STARTTLS; the connection fails when the server doesn't offer it.</summary>
    StartTls = 1,
}
