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

    /// <summary>New items one sender may raise per hour; more are ignored (stops floods and mail loops).</summary>
    public int MaxItemsPerSenderPerHour { get; set; } = 20;

    /// <summary>The log of processed messages (which holds sender addresses and subjects) is deleted after this.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Addresses never processed, such as the notification sender. The mailboxes themselves are always ignored.</summary>
    public List<string> IgnoreSenders { get; set; } = [];

    public SenderVerificationOptions SenderVerification { get; set; } = new();

    public List<MailboxOptions> Mailboxes { get; set; } = [];

    internal bool IsValid() =>
        PollInterval >= TimeSpan.FromSeconds(5) && PollInterval <= TimeSpan.FromHours(1)
        && BatchSize is >= 1 and <= 100
        && MaxItemsPerSenderPerHour is >= 1 and <= 1000
        && Retention >= TimeSpan.FromDays(1)
        && IgnoreSenders.TrueForAll(a => MailAddress.TryCreate(a, out _))
        && Mailboxes.Select(m => m.Key).Distinct(StringComparer.Ordinal).Count() == Mailboxes.Count
        && Mailboxes.TrueForAll(m => m.IsValid())
        && (!Enabled || Mailboxes.Count > 0);

    [GeneratedRegex("^[a-z][a-z0-9_-]{1,62}$")]
    internal static partial Regex KeyPattern();
}

/// <summary>
/// Email's From address is easy to forge, so a message only counts as coming from its sender when the receiving mail
/// system vouches for it. Every option is off by default; with none turned on, nothing is processed.
/// </summary>
public sealed class SenderVerificationOptions
{
    /// <summary>
    /// The authserv-id your receiving mail server writes in Authentication-Results. When set, only headers with this id
    /// count. When empty, only the topmost Authentication-Results header counts, which suits Exchange Online: it adds
    /// its own header without an id, above any the sender included.
    /// </summary>
    public string? AuthServId { get; set; }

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

    public GraphMailboxOptions Graph { get; set; } = new();

    internal bool IsValid() =>
        EmailIntakeOptions.KeyPattern().IsMatch(Key)
        && MailAddress.TryCreate(Address, out _)
        && EmailIntakeOptions.KeyPattern().IsMatch(DefaultTypeKey)
        && Graph.IsValid();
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
        && Authority is { IsAbsoluteUri: true, Scheme: "https" } && BaseUrl is { IsAbsoluteUri: true, Scheme: "https" };
}
