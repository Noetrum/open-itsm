using System.ComponentModel.DataAnnotations;

namespace Noetrum.Host;

/// <summary>The React app in <c>web/</c>, built into the API image and served from the same origin.</summary>
public sealed class WebAppOptions : IValidatableObject
{
    public const string SectionName = "WebApp";

    /// <summary>Serves the app and <c>/app-config.json</c>. When the files are missing, only the config is served (dev uses Vite).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Directory holding the built app (<c>index.html</c> and <c>assets/</c>), relative to the content root.</summary>
    [Required]
    public string RootPath { get; set; } = "wwwroot";

    /// <summary>
    /// Issuer URL as browsers reach it. Defaults to <c>Oidc:Authority</c>; set it when the API reaches the
    /// identity provider on a different address than browsers do (for example inside a container network).
    /// </summary>
    public Uri? OidcAuthority { get; set; }

    /// <summary>The public (PKCE) client the app signs in with.</summary>
    [Required]
    public string OidcClientId { get; set; } = "noetrum-web";

    /// <summary>
    /// Where the app's Help links point: the administrator guide (<c>docs/admin</c>). Defaults to the guide on GitHub;
    /// point it at your own copy to match your release or keep people inside your network.
    /// </summary>
    public Uri DocsBaseUrl { get; set; } = new("https://github.com/Noetrum/open-itsm/blob/main/docs/admin/");

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (OidcAuthority is not null && (!OidcAuthority.IsAbsoluteUri || (OidcAuthority.Scheme != Uri.UriSchemeHttps && OidcAuthority.Scheme != Uri.UriSchemeHttp)))
        {
            yield return new ValidationResult("WebApp:OidcAuthority must be an absolute http(s) URL.", [nameof(OidcAuthority)]);
        }

        if (!DocsBaseUrl.IsAbsoluteUri || (DocsBaseUrl.Scheme != Uri.UriSchemeHttps && DocsBaseUrl.Scheme != Uri.UriSchemeHttp))
        {
            yield return new ValidationResult("WebApp:DocsBaseUrl must be an absolute http(s) URL.", [nameof(DocsBaseUrl)]);
        }
    }
}
