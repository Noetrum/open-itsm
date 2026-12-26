using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace Noetrum.Host;

/// <summary>
/// Serves the built web app from the API's origin, so the app needs no CORS and one Content Security
/// Policy covers it. API routes always win; unknown <c>/api</c> paths stay 404 instead of returning the app.
/// </summary>
internal static class WebAppHosting
{
    public const string ConfigPath = "/app-config.json";
    private const string IndexFile = "index.html";

    public static WebApplication UseNoetrumWebApp(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<WebAppOptions>>().Value;
        if (!options.Enabled)
        {
            HostLog.WebAppDisabled(app.Logger);
            return app;
        }

        var oidc = app.Services.GetRequiredService<IOptions<OidcOptions>>().Value;
        var authority = options.OidcAuthority ?? oidc.Authority!;

        app.MapGet(ConfigPath, (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-cache";
                return TypedResults.Json(new WebAppConfig(authority.ToString(), options.OidcClientId, DocsBase(options.DocsBaseUrl)));
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        var root = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, options.RootPath));
        if (!File.Exists(Path.Combine(root, IndexFile)))
        {
            HostLog.WebAppNotFound(app.Logger, root);
            return app;
        }

        var contentSecurityPolicy = BuildContentSecurityPolicy(authority);
        var staticFiles = new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            OnPrepareResponse = context => ApplyHeaders(context.Context, contentSecurityPolicy),
        };

        app.UseStaticFiles(staticFiles);

        // Unknown API paths keep their 404 (as problem details via status code pages) instead of the app.
        app.MapFallback("/api/{**path}", context =>
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        // Client-side routes (/work-items/new, /auth/callback, ...) all load the app shell.
        app.MapFallbackToFile("{*path:nonfile}", IndexFile, staticFiles)
            .AllowAnonymous()
            .ExcludeFromDescription();

        HostLog.WebAppServed(app.Logger, root);
        return app;
    }

    /// <summary>
    /// Scripts, styles and API calls only from this origin; the identity provider is allowed for sign-in
    /// (token requests), silent renewal (hidden iframe) and the login form post-back.
    /// </summary>
    internal static string BuildContentSecurityPolicy(Uri authority)
    {
        var idp = authority.GetLeftPart(UriPartial.Authority);
        return string.Join("; ",
            "default-src 'self'",
            "script-src 'self'",
            "style-src 'self'",
            "img-src 'self' data:",
            "font-src 'self'",
            $"connect-src 'self' {idp}",
            $"frame-src {idp}",
            $"form-action 'self' {idp}",
            "frame-ancestors 'self'",
            "base-uri 'self'",
            "object-src 'none'");
    }

    /// <summary>Help links append a page name, so the base must end in a slash.</summary>
    private static string DocsBase(Uri url)
    {
        var value = url.ToString();
        return value.EndsWith('/') ? value : value + "/";
    }

    private static void ApplyHeaders(HttpContext context, string contentSecurityPolicy)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = contentSecurityPolicy;
        // The silent-renew callback page loads in a same-origin iframe, so DENY would break it.
        headers.XFrameOptions = "SAMEORIGIN";
        // Vite fingerprints everything under /assets; the shell and other files must revalidate.
        headers.CacheControl = context.Request.Path.StartsWithSegments("/assets", StringComparison.Ordinal)
            ? "public, max-age=31536000, immutable"
            : "no-cache";
    }
}

/// <summary>Deployment settings for the web app; see <c>web/src/config.ts</c>.</summary>
internal sealed record WebAppConfig(string OidcAuthority, string OidcClientId, string DocsBaseUrl);
