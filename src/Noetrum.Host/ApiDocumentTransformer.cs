using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Noetrum.Host;

/// <summary>Names the API and declares that every operation needs an OIDC bearer token (user or client credentials).</summary>
internal sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    public const string SchemeName = "Bearer";
    public const string LicenseIdentifier = "GPL-3.0-only";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "Noetrum ITSM API",
            Version = "v1",
            Description = "Every capability of the Noetrum web app. Errors are RFC 9457 problem details; lists use cursor pagination; " +
                          "updates use JSON Merge Patch with If-Match.",
            // OpenAPI 3.1 makes identifier and url mutually exclusive; the SPDX id is the unambiguous one.
            License = new OpenApiLicense { Name = "GNU General Public License v3.0 only", Identifier = LicenseIdentifier },
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "An access token (JWT) from the configured OpenID Connect provider, or a Noetrum API key (nk_...) issued to a registered integration client.",
        };

        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] }];
        return Task.CompletedTask;
    }
}
