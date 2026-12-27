namespace Noetrum.Connectors.Entra;

/// <summary>The Noetrum server people are synced to.</summary>
internal sealed class NoetrumOptions
{
    public const string SectionName = "Noetrum";

    public Uri? Url { get; set; }

    /// <summary>API key of an integration client that holds <c>people.manage</c>. Keep it in a secret store or environment variable.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Allows an http address, which sends the API key unencrypted. Only for a private container network.</summary>
    public bool AllowInsecureHttp { get; set; }

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(ApiKey)
        && Url is { IsAbsoluteUri: true } url
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && (AllowInsecureHttp || url.IsLoopback)));
}

/// <summary>The Microsoft Entra tenant to read, through an app registration (client credentials).</summary>
internal sealed class EntraOptions
{
    public const string SectionName = "Entra";

    /// <summary>The tenant's id (a GUID, not a domain name): it's part of the issuer people sign in with.</summary>
    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Only sync members of this group (object id), including through nested groups. Leaving it deactivates people.</summary>
    public string? GroupId { get; set; }

    public bool IncludeGuests { get; set; }

    public Uri Authority { get; set; } = new("https://login.microsoftonline.com/");

    public Uri GraphBaseUrl { get; set; } = new("https://graph.microsoft.com/v1.0/");

    internal string Issuer => new Uri(Authority, $"{Guid.Parse(TenantId):D}/v2.0").ToString();

    internal bool IsValid() =>
        Guid.TryParse(TenantId, out _) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && (string.IsNullOrEmpty(GroupId) || Guid.TryParse(GroupId, out _))
        && IsBase(Authority) && IsBase(GraphBaseUrl);

    // Relative URLs resolve against the last '/', so without a trailing slash "/v1.0" would be dropped.
    private static bool IsBase(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.AbsolutePath.EndsWith('/');
}

internal sealed class SyncOptions
{
    public const string SectionName = "Sync";

    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Also sync the members of Noetrum groups that are linked to an Entra group. Off by default because it needs more access:
    /// <c>groups.manage</c> and <c>people.read</c> in Noetrum and <c>GroupMember.Read.All</c> in Graph.
    /// </summary>
    public bool Groups { get; set; }

    /// <summary>
    /// The share of synced people one run may deactivate (or five people, if that's more). Above it nobody is, in case the
    /// directory was misread or the scope was changed by mistake. Raise it for a run that is meant to remove more.
    /// </summary>
    public int MaxDeactivationPercent { get; set; } = 10;

    internal bool IsValid() =>
        Interval >= TimeSpan.FromMinutes(5) && Interval <= TimeSpan.FromDays(1) && MaxDeactivationPercent is >= 0 and <= 100;
}
