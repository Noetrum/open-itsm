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

    internal bool IsValid() => AllowListRefreshInterval >= TimeSpan.FromSeconds(1) && AllowListRefreshInterval <= TimeSpan.FromMinutes(10);
}
