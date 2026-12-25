using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Noetrum.Host;

/// <summary>Names the API and declares that every operation needs an OIDC bearer token (user or client credentials).</summary>
internal sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    public const string SchemeName = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "Noetrum ITSM API",
            Version = "v1",
            Description = "Every capability of the Noetrum web app. Errors are RFC 9457 problem details; lists use cursor pagination; " +
                          "updates use JSON Merge Patch with If-Match.",
            License = new OpenApiLicense { Name = "GNU General Public License v3.0", Url = new Uri("https://www.gnu.org/licenses/gpl-3.0.html") },
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Access token from the configured OpenID Connect provider.",
        };

        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] }];
        return Task.CompletedTask;
    }
}
