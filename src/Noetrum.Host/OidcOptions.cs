using System.ComponentModel.DataAnnotations;

namespace Noetrum.Host;

/// <summary>The OpenID Connect provider that issues access tokens for the API.</summary>
public sealed class OidcOptions : IValidatableObject
{
    public const string SectionName = "Oidc";

    /// <summary>Issuer URL, e.g. <c>https://login.microsoftonline.com/{tenant}/v2.0</c> or a Keycloak realm URL.</summary>
    [Required]
    public Uri? Authority { get; set; }

    /// <summary>Expected <c>aud</c> claim for API tokens.</summary>
    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Only disable for local development against an HTTP identity provider.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Authority is { IsAbsoluteUri: false })
        {
            yield return new ValidationResult("Oidc:Authority must be an absolute URL.", [nameof(Authority)]);
        }
        else if (Authority is not null && RequireHttpsMetadata && Authority.Scheme != Uri.UriSchemeHttps)
        {
            yield return new ValidationResult("Oidc:Authority must use HTTPS unless Oidc:RequireHttpsMetadata is false.", [nameof(Authority)]);
        }
    }
}
