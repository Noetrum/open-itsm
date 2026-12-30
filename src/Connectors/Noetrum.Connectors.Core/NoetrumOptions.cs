namespace Noetrum.Connectors.Core;

/// <summary>The Noetrum server a connector works with.</summary>
internal sealed class NoetrumOptions
{
    public const string SectionName = "Noetrum";

    public Uri? Url { get; set; }

    /// <summary>API key of an integration client with only the permissions the connector needs. Keep it in a secret store or environment variable.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Allows an http address, which sends the API key unencrypted. Only for a private container network.</summary>
    public bool AllowInsecureHttp { get; set; }

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(ApiKey) && IsUsable(Url, AllowInsecureHttp);

    /// <summary>Keys go to this address, so it has to be https, but for a server on the same machine.</summary>
    internal static bool IsUsable(Uri? address, bool allowInsecureHttp) =>
        address is { IsAbsoluteUri: true } url
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && (allowInsecureHttp || url.IsLoopback)));
}
