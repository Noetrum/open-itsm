using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Web;

/// <summary>
/// CORS for <c>/api</c> from the admin-managed origin list only. Unlisted origins get no CORS headers, so
/// browsers block the response. Requests are never rejected here: authentication and permissions still
/// decide what any caller may do, and same-origin requests (the web app itself) skip the lookup.
/// </summary>
internal sealed class AllowListCorsPolicyProvider(AllowListCache cache, ILogger<AllowListCorsPolicyProvider> logger) : ICorsPolicyProvider
{
    internal static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    internal static readonly string[] AllowedHeaders = ["Authorization", "Content-Type", "Accept", "If-Match", "If-None-Match", "Idempotency-Key", "X-Time-Zone"];
    internal static readonly string[] ExposedHeaders = ["ETag", "Location", "Idempotent-Replayed", "Retry-After"];

    public async Task<CorsPolicy?> GetPolicyAsync(HttpContext context, string? policyName)
    {
        var request = context.Request;
        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0
            || !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // The CORS headers depend on Origin. The framework only adds Vary for multi-origin policies, and
        // each policy here names just the caller, so add it for every cross-origin API response.
        context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.Origin);

        var snapshot = await cache.GetAsync(context.RequestAborted);
        if (!snapshot.IsOriginAllowed(origin))
        {
            Log.OriginNotAllowed(logger, origin);
            return null;
        }

        // Tokens travel in the Authorization header, never cookies, so credentials mode stays off.
        return new CorsPolicyBuilder()
            .WithOrigins(origin)
            .WithMethods(AllowedMethods)
            .WithHeaders(AllowedHeaders)
            .WithExposedHeaders(ExposedHeaders)
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10))
            .Build();
    }
}
