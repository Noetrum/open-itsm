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

    internal bool IsValid() => AllowListRefreshInterval >= TimeSpan.FromSeconds(1) && AllowListRefreshInterval <= TimeSpan.FromMinutes(10);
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
