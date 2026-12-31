namespace Noetrum.Connectors.Graph;

/// <summary>The Microsoft Entra tenant to read, through an app registration (client credentials).</summary>
internal class TenantOptions
{
    public const string SectionName = "Entra";

    /// <summary>The tenant's id (a GUID, not a domain name): it's part of the issuer people sign in with.</summary>
    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    public Uri Authority { get; set; } = new("https://login.microsoftonline.com/");

    public Uri GraphBaseUrl { get; set; } = new("https://graph.microsoft.com/v1.0/");

    internal string Issuer => new Uri(Authority, $"{Guid.Parse(TenantId):D}/v2.0").ToString();

    internal Uri TokenUrl => new(Authority, $"{Uri.EscapeDataString(TenantId)}/oauth2/v2.0/token");

    internal virtual bool IsValid() =>
        Guid.TryParse(TenantId, out _) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && IsBase(Authority) && IsBase(GraphBaseUrl);

    // Relative URLs resolve against the last '/', so without a trailing slash "/v1.0" would be dropped.
    private static bool IsBase(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.AbsolutePath.EndsWith('/');
}
