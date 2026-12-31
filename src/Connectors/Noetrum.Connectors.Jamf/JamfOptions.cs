namespace Noetrum.Connectors.Jamf;

/// <summary>What to read, and the API client to read it with.</summary>
internal sealed class JamfOptions
{
    public const string SectionName = "Jamf";

    /// <summary>The Jamf Pro server, such as <c>https://example.jamfcloud.com</c>.</summary>
    public Uri? Url { get; set; }

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Also read iPhones, iPads and Apple TVs.</summary>
    public bool IncludeMobileDevices { get; set; } = true;

    /// <summary>Also report the applications on Macs. Those on phones and tablets are never read.</summary>
    public bool ReadSoftware { get; set; } = true;

    /// <summary>The configuration item type for Macs: <c>computer</c> or another type derived from hardware.</summary>
    public string ComputerType { get; set; } = "computer";

    /// <summary>The type for the other devices.</summary>
    public string MobileType { get; set; } = "mobile_device";

    internal bool IsValid() =>
        Url is { IsAbsoluteUri: true, Scheme: "https", AbsolutePath: "/", Query: "", UserInfo: "" }
        && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && !string.IsNullOrWhiteSpace(ComputerType) && !string.IsNullOrWhiteSpace(MobileType);
}
