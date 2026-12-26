namespace Noetrum.Modules.Notifications;

public sealed class NotificationsOptions
{
    public const string SectionName = "Notifications";

    /// <summary>
    /// Groups larger than this aren't notified member by member when an item is routed to them (a log warning says
    /// so); use queues for big teams.
    /// </summary>
    public int MaxGroupRecipients { get; set; } = 50;

    /// <summary>In-app notifications older than this are deleted.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(90);

    public EmailOptions Email { get; set; } = new();

    internal bool IsValid() =>
        MaxGroupRecipients is >= 0 and <= 1000 && Retention >= TimeSpan.FromDays(1) && Email.IsValid();
}

public enum SmtpSecurity
{
    /// <summary>Upgrade the connection with STARTTLS before authenticating (port 587).</summary>
    StartTls = 0,

    /// <summary>No encryption. Only for a local relay or a development mail catcher.</summary>
    None = 1,
}

public sealed class EmailOptions
{
    /// <summary>Queue and send emails. Off by default: notifications then appear in the app only.</summary>
    public bool Enabled { get; set; }

    /// <summary>Run the delivery worker in this process.</summary>
    public bool RunWorker { get; set; } = true;

    /// <summary>The web app's public address, for links in emails (e.g. <c>https://itsm.example.com</c>).</summary>
    public Uri? AppBaseUrl { get; set; }

    /// <summary>Sender address, e.g. <c>Noetrum &lt;itsm@example.com&gt;</c>.</summary>
    public string? From { get; set; }

    public SmtpSettings Smtp { get; set; } = new();

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int BatchSize { get; set; } = 20;

    public int MaxAttempts { get; set; } = 6;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Sent and failed emails are deleted after this, since they hold addresses.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(14);

    internal bool IsValid() =>
        PollInterval >= TimeSpan.FromMilliseconds(100) && PollInterval <= TimeSpan.FromMinutes(5)
        && BatchSize is >= 1 and <= 200
        && MaxAttempts is >= 1 and <= 50
        && RetryBaseDelay >= TimeSpan.FromSeconds(1) && RetryMaxDelay >= RetryBaseDelay && RetryMaxDelay <= TimeSpan.FromDays(1)
        && Retention >= TimeSpan.FromDays(1)
        && Smtp.Timeout >= TimeSpan.FromSeconds(1) && Smtp.Timeout <= TimeSpan.FromMinutes(5)
        && (!Enabled || IsConfigured());

    private bool IsConfigured() =>
        AppBaseUrl is { IsAbsoluteUri: true } url && (url.Scheme == Uri.UriSchemeHttps || url.IsLoopback)
        && !string.IsNullOrWhiteSpace(From) && System.Net.Mail.MailAddress.TryCreate(From, out _)
        && !string.IsNullOrWhiteSpace(Smtp.Host) && Smtp.Port is >= 1 and <= 65535
        && Enum.IsDefined(Smtp.Security)
        // A password over an unencrypted connection would cross the network in the clear.
        && (Smtp.Security == SmtpSecurity.StartTls || string.IsNullOrEmpty(Smtp.Password));
}

public sealed class SmtpSettings
{
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;

    /// <summary>Leave empty for a relay that doesn't need sign-in.</summary>
    public string? Username { get; set; }

    /// <summary>Supply through a secret store or environment variable, never in a committed settings file.</summary>
    public string? Password { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
