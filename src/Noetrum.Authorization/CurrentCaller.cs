using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

/// <summary>Who is calling, what groups they're in, and what they may do. Used for record-level (row) checks.</summary>
/// <param name="ClientId">For service principals, the normalized client id of the integration; otherwise null.</param>
/// <param name="AgentDevice">For device agents, the external id of the only device they may report; otherwise null.</param>
public sealed record Caller(string? Subject, bool IsServicePrincipal, IReadOnlySet<string> Groups, EffectivePermissions Permissions, string? ClientId = null, string? AgentDevice = null)
{
    /// <summary>The zone the caller's days are in, for dates in searches and reports.</summary>
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Utc;

    public static Caller Anonymous { get; } = new(null, false, new HashSet<string>(StringComparer.Ordinal), EffectivePermissions.None);
}

public interface ICurrentCaller
{
    ValueTask<Caller> GetAsync(CancellationToken cancellationToken);
}

internal sealed class HttpCurrentCaller(
    IHttpContextAccessor httpContextAccessor,
    RequestPermissions requestPermissions,
    IOptionsMonitor<SecurityOptions> options) : ICurrentCaller
{
    public async ValueTask<Caller> GetAsync(CancellationToken cancellationToken)
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return Caller.Anonymous;
        }

        var settings = options.CurrentValue;
        var permissions = await requestPermissions.GetAsync(user, cancellationToken);
        var groups = user.FindAll(settings.GroupClaimType).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);

        var isServicePrincipal = ServicePrincipals.IsServicePrincipal(user, settings);
        return new Caller(
            user.FindFirst(settings.SubjectClaimType)?.Value,
            isServicePrincipal,
            groups,
            permissions,
            isServicePrincipal && ServicePrincipals.GetClientId(user, settings) is { } clientId ? ServicePrincipals.NormalizeClientId(clientId) : null,
            AgentPrincipals.GetDevice(user))
        {
            TimeZone = CallerTimeZone.Of(httpContextAccessor.HttpContext!.Request),
        };
    }
}
