namespace Noetrum.Connectors.Azure;

/// <summary>What to read, and the app registration to read it with.</summary>
internal sealed class AzureOptions
{
    public const string SectionName = "Azure";

    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Ids of the subscriptions to read. Empty for all the app registration may read.</summary>
    public IList<string> Subscriptions { get; } = [];

    /// <summary>The configuration item type for virtual machines: <c>server</c> or another type derived from hardware.</summary>
    public string ServerType { get; set; } = "server";

    public Uri Authority { get; set; } = new("https://login.microsoftonline.com/");

    public Uri ManagementUrl { get; set; } = new("https://management.azure.com/");

    internal bool IsValid() =>
        Guid.TryParse(TenantId, out _) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && Subscriptions.All(s => Guid.TryParse(s, out _)) && !string.IsNullOrWhiteSpace(ServerType)
        && IsRoot(Authority) && IsRoot(ManagementUrl);

    private static bool IsRoot(Uri? uri) => uri is { IsAbsoluteUri: true, Scheme: "https", AbsolutePath: "/" };
}
