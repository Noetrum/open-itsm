using System.ComponentModel.DataAnnotations;

namespace Noetrum.Modules.Integrations;

public sealed class IntegrationsOptions
{
    public const string SectionName = "Integrations";

    /// <summary>
    /// How long each API instance trusts its cached allow lists. Changes made through one instance apply
    /// there immediately and on the others within this interval.
    /// </summary>
    public TimeSpan AllowListRefreshInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Allows <c>http://localhost</c>-style origins (loopback only) in the browser origin list. For
    /// development; production origins must use HTTPS.
    /// </summary>
    public bool AllowInsecureLoopbackOrigins { get; set; }

    /// <summary>Requests per minute to <c>/api</c>, per caller. Rejected requests get 429 with Retry-After.</summary>
    public RateLimitOptions RateLimits { get; set; } = new();

    public WebhookOptions Webhooks { get; set; } = new();

    public EventFeedOptions Events { get; set; } = new();

    internal bool IsValid() =>
        AllowListRefreshInterval >= TimeSpan.FromSeconds(1) && AllowListRefreshInterval <= TimeSpan.FromMinutes(10)
        && Webhooks.IsValid() && Events.IsValid();
}

public sealed class RateLimitOptions
{
    public const int MaxPerMinute = 1_000_000;

    public bool Enabled { get; set; } = true;

    /// <summary>Default per integration client; a client can have its own limit.</summary>
    [Range(1, MaxPerMinute)]
    public int ClientPerMinute { get; set; } = 600;

    /// <summary>Per signed-in person.</summary>
    [Range(1, MaxPerMinute)]
    public int UserPerMinute { get; set; } = 1200;

    /// <summary>Per address for calls that aren't authenticated (including failed API keys), which limits key guessing.</summary>
    [Range(1, MaxPerMinute)]
    public int AnonymousPerMinute { get; set; } = 120;
}

public sealed class WebhookOptions
{
    /// <summary>Run the delivery worker in this process.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    public int BatchSize { get; set; } = 20;

    /// <summary>Attempts before a delivery is dead-lettered (kept for inspection and redelivery).</summary>
    public int MaxAttempts { get; set; } = 8;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Per request, including connecting.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Allows <c>http://</c> webhook URLs. For development only; production webhooks must use HTTPS.</summary>
    public bool AllowInsecureUrls { get; set; }

    /// <summary>
    /// Private, loopback and link-local addresses are blocked to prevent server-side request forgery. List CIDR
    /// ranges here to allow internal receivers (e.g. <c>10.20.0.0/16</c>). Set by operators, not through the API.
    /// </summary>
    public string[] AllowedPrivateNetworks { get; set; } = [];

    /// <summary>
    /// Encrypts signing secrets in the database: 32 random bytes, base64. Supply through a secret store or environment
    /// variable, never in a committed settings file. Without it, webhooks can't be created or get a new secret.
    /// </summary>
    public string? SecretKey { get; set; }

    /// <summary>Earlier keys, still accepted for decryption while startup re-encrypts secrets with <see cref="SecretKey"/>.</summary>
    public string[] PreviousSecretKeys { get; set; } = [];

    internal bool HasValidKeys() =>
        (string.IsNullOrEmpty(SecretKey) || Application.WebhookSecretProtector.IsValidKey(SecretKey))
        && PreviousSecretKeys.All(Application.WebhookSecretProtector.IsValidKey);

    internal bool IsValid() =>
        PollInterval > TimeSpan.Zero && BatchSize is > 0 and <= 200 && MaxAttempts is > 0 and <= 50
        && RetryBaseDelay > TimeSpan.Zero && RetryMaxDelay >= RetryBaseDelay
        && Timeout > TimeSpan.Zero && Timeout <= TimeSpan.FromMinutes(1)
        && AllowedPrivateNetworks.All(n => System.Net.IPNetwork.TryParse(n, out _));
}

public sealed class EventFeedOptions
{
    /// <summary>The CloudEvents <c>source</c> of every event.</summary>
    public string Source { get; set; } = "/noetrum";

    /// <summary>How long events (and their webhook deliveries) are kept.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// The feed only returns events recorded at least this long ago. Several instances record events in
    /// parallel, so a later sequence number can commit first; waiting lets earlier ones land before a cursor passes them.
    /// </summary>
    public TimeSpan SettleDelay { get; set; } = TimeSpan.FromSeconds(2);

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(Source) && Retention >= TimeSpan.FromDays(1) && SettleDelay >= TimeSpan.Zero && SettleDelay <= TimeSpan.FromMinutes(1);
}
