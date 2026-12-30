using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Web;

/// <summary>
/// Fixed one-minute windows per caller on <c>/api</c>: integration clients by client id (their own limit or the
/// default), device agents each on their own, people by subject, and unauthenticated callers by address. Runs after authentication and the
/// client network check, so it knows who is calling.
/// </summary>
internal static class RateLimiting
{
    public static void Configure(RateLimiterOptions options)
    {
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(Partition);
        options.OnRejected = RejectAsync;
    }

    private static RateLimitPartition<string> Partition(HttpContext context)
    {
        var limits = context.RequestServices.GetRequiredService<IOptionsMonitor<IntegrationsOptions>>().CurrentValue.RateLimits;
        if (!limits.Enabled || !context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        // The limit is part of the key, so a changed limit takes effect on the client's next request.
        if (context.Features.Get<IntegrationClientFeature>() is { } feature)
        {
            if (AgentPrincipals.GetDevice(context.User) is { } device)
            {
                return PerMinute($"agent:{feature.Client.ClientId}:{device}:{limits.AgentPerMinute}", limits.AgentPerMinute);
            }

            var limit = feature.Client.RateLimitPerMinute ?? limits.ClientPerMinute;
            return PerMinute($"client:{feature.Client.ClientId}:{limit}", limit);
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var subjectClaim = context.RequestServices.GetRequiredService<IOptionsMonitor<SecurityOptions>>().CurrentValue.SubjectClaimType;
            var subject = context.User.FindFirst(subjectClaim)?.Value ?? "unknown";
            return PerMinute($"user:{subject}:{limits.UserPerMinute}", limits.UserPerMinute);
        }

        var address = context.Connection.RemoteIpAddress is { } remote ? AddressKey(remote) : "unknown";
        return PerMinute($"address:{address}:{limits.AnonymousPerMinute}", limits.AnonymousPerMinute);
    }

    /// <summary>
    /// One caller's addresses share a limit. An IPv6 network is given to a site or a machine as a /64 at least, so
    /// counting single addresses would hand out a new limit for each of billions of them.
    /// </summary>
    private static string AddressKey(IPAddress remote)
    {
        var address = AllowListRules.Canonical(remote);
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        bytes.AsSpan(8).Clear();
        return $"{new IPAddress(bytes)}/64";
    }

    private static RateLimitPartition<string> PerMinute(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        });

    private static async ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var context = rejected.HttpContext;
        var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)) : 60;
        context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);

        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimiting));
        var caller = context.Features.Get<IntegrationClientFeature>()?.Client.ClientId is { } clientId ? $"client {clientId}"
            : context.User.Identity?.IsAuthenticated == true ? "a signed-in person"
            : "an unauthenticated caller";
        Log.RateLimited(logger, caller, context.Request.Path, retryAfter);

        await TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too many requests",
                detail: $"Rate limit reached. Retry after {retryAfter} seconds.")
            .ExecuteAsync(context);
    }
}
