using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Web;

public static class ApiKeyAuthentication
{
    public const string SchemeName = "NoetrumApiKey";

    /// <summary>Claim carrying the key's public prefix, so logs can tell a client's keys apart.</summary>
    public const string KeyPrefixClaimType = "noetrum_api_key";

    /// <summary>
    /// The OData feed, the only place a key may also be sent as the password of Basic authentication (with any user
    /// name): Excel and Power BI can't send a Bearer key.
    /// </summary>
    private static readonly PathString BasicPath = "/api/v1/odata";

    private const string BearerPrefix = "Bearer ";
    private const string BasicPrefix = "Basic ";

    /// <summary>True when the request presents a Noetrum API key (<c>Authorization: Bearer nk_…</c>, or <c>na_…</c> from an agent) rather than a token.</summary>
    public static bool IsApiKeyRequest(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Headers.Authorization is [{ } value]
            && ((value.StartsWith(BearerPrefix, StringComparison.Ordinal) && ApiKeySecrets.HasMarker(value[BearerPrefix.Length..])) || (TakesBasic(context.Request) && IsBasic(value)));
    }

    /// <summary>
    /// True when a request without credentials should be answered by asking for a key: Excel only offers a user name and
    /// password if the server says it takes them.
    /// </summary>
    public static bool ShouldAskForKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Headers.Authorization.Count == 0 && TakesBasic(context.Request);
    }

    internal static bool TakesBasic(HttpRequest request) => request.Path.StartsWithSegments(BasicPath, StringComparison.OrdinalIgnoreCase);

    private static bool IsBasic(string authorization) => authorization.StartsWith(BasicPrefix, StringComparison.OrdinalIgnoreCase);

    internal static string? PresentedKey(HttpRequest request)
    {
        if (request.Headers.Authorization is not [{ } value])
        {
            return null;
        }

        return value.StartsWith(BearerPrefix, StringComparison.Ordinal) ? value[BearerPrefix.Length..].Trim()
            : TakesBasic(request) && IsBasic(value) ? Password(value[BasicPrefix.Length..].Trim())
            : null;
    }

    private static string? Password(string credentials)
    {
        var bytes = new byte[credentials.Length];
        if (!Convert.TryFromBase64String(credentials, bytes, out var length))
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(bytes, 0, length);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? null : text[(colon + 1)..];
    }
}

/// <summary>
/// Authenticates API keys as the integration client that owns them: a service principal whose permissions,
/// allowed networks and rate limit are the client's. Every failure looks the same to the caller.
/// </summary>
internal sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IntegrationsDbContext db,
    TimeProvider timeProvider,
    IOptionsMonitor<SecurityOptions> securityOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    private const string Invalid = "Invalid API key.";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var presented = ApiKeyAuthentication.PresentedKey(Request);
        if (presented is null || !ApiKeySecrets.HasMarker(presented))
        {
            return AuthenticateResult.NoResult();
        }

        if (!ApiKeySecrets.TryParse(presented, out var prefix, out var secret))
        {
            Log.ApiKeyRejected(Logger, "(malformed)", "the key is malformed");
            return AuthenticateResult.Fail(Invalid);
        }

        if (presented.StartsWith(ApiKeySecrets.AgentMarker, StringComparison.Ordinal))
        {
            return await AuthenticateAgentAsync(prefix, secret);
        }

        var key = await db.ApiKeys.AsNoTracking()
            .Where(k => k.Prefix == prefix)
            .Join(db.Clients, k => k.IntegrationClientId, c => c.Id, (k, c) => new
            {
                k.SecretHash,
                k.ExpiresAt,
                k.RevokedAt,
                k.Permissions,
                c.ClientId,
                c.Name,
                c.IsEnabled,
            })
            .SingleOrDefaultAsync(Context.RequestAborted);

        var now = timeProvider.GetUtcNow();
        var reason = key is null ? "no key has this prefix"
            : !ApiKeySecrets.Matches(secret, key.SecretHash) ? "the secret doesn't match"
            : key.RevokedAt is not null ? "the key is revoked"
            : key.ExpiresAt <= now ? "the key has expired"
            : !key.IsEnabled ? "the client is disabled"
            : null;
        if (reason is not null || key is null)
        {
            Log.ApiKeyRejected(Logger, prefix, reason ?? "no key has this prefix");
            return AuthenticateResult.Fail(Invalid);
        }

        // A key with its own permissions narrows the client's, exactly like a down-scoped token.
        var scope = key.Permissions.Count > 0 ? new[] { new Claim("scope", string.Join(' ', key.Permissions)) } : [];
        Log.ApiKeyAccepted(Logger, key.ClientId, prefix);
        return Accept($"client:{key.ClientId}", key.ClientId, key.Name, prefix, scope);
    }

    /// <summary>
    /// An agent is its fleet's client, narrowed to reporting one device. Its subject is its own, so the audit log and stored
    /// idempotent answers tell devices apart.
    /// </summary>
    private async Task<AuthenticateResult> AuthenticateAgentAsync(string prefix, string secret)
    {
        var found = await db.Agents.AsNoTracking()
            .Where(a => a.KeyPrefix == prefix || a.NextKeyPrefix == prefix)
            .Join(db.Clients, a => a.IntegrationClientId, c => c.Id, (agent, c) => new { agent, c.ClientId, c.Name, c.IsEnabled })
            .FirstOrDefaultAsync(Context.RequestAborted);

        var isNext = found is not null && found.agent.NextKeyPrefix == prefix;
        var hash = isNext ? found?.agent.NextKeyHash : found?.agent.KeyHash;
        var expiresAt = isNext ? found?.agent.NextKeyExpiresAt : found?.agent.KeyExpiresAt;
        var reason = found is null || hash is null || expiresAt is null ? "no device has a key with this prefix"
            : !ApiKeySecrets.Matches(secret, hash) ? "the secret doesn't match"
            : expiresAt <= timeProvider.GetUtcNow() ? "the device's key has expired"
            : !found.IsEnabled ? "the client is disabled"
            : null;
        if (reason is not null || found is null)
        {
            Log.ApiKeyRejected(Logger, prefix, reason ?? "no device has a key with this prefix");
            return AuthenticateResult.Fail(Invalid);
        }

        if (isNext)
        {
            await StartUsingNextKeyAsync(found.agent.Id, prefix);
        }

        Log.AgentAccepted(Logger, found.agent.ExternalId, found.ClientId, prefix);
        return Accept(
            $"agent:{found.agent.Id:D}", found.ClientId, found.Name, prefix,
            [new Claim("scope", CorePermissions.CmdbDiscover), new Claim(AgentPrincipals.DeviceClaimType, found.agent.ExternalId)]);
    }

    /// <summary>
    /// Whoever presents the new key has received it, so the old one can go. Set-based: of two first calls at once, the second
    /// changes nothing. The key's issue is what gets audited.
    /// </summary>
    private Task<int> StartUsingNextKeyAsync(Guid agentId, string prefix) =>
        db.Agents.Where(a => a.Id == agentId && a.NextKeyPrefix == prefix)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(a => a.KeyPrefix, a => a.NextKeyPrefix)
                    .SetProperty(a => a.KeyHash, a => a.NextKeyHash)
                    .SetProperty(a => a.KeyExpiresAt, a => a.NextKeyExpiresAt)
                    .SetProperty(a => a.NextKeyPrefix, (string?)null)
                    .SetProperty(a => a.NextKeyHash, (byte[]?)null)
                    .SetProperty(a => a.NextKeyExpiresAt, (DateTimeOffset?)null),
                Context.RequestAborted);

    private AuthenticateResult Accept(string subject, string clientId, string name, string prefix, IEnumerable<Claim> extra)
    {
        var settings = securityOptions.CurrentValue;
        var claims = new List<Claim>
        {
            new(settings.SubjectClaimType, subject),
            new("idtyp", "app"),
            new("name", name),
            new(ApiKeyAuthentication.KeyPrefixClaimType, prefix),
        };

        // Under every configured client id claim, so the network check and resolver find it however they're set up.
        claims.AddRange(settings.ClientIdClaimTypes.Distinct(StringComparer.Ordinal).Select(type => new Claim(type, clientId)));
        claims.AddRange(extra);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, ApiKeyAuthentication.SchemeName, "name", "roles"));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, ApiKeyAuthentication.SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = ApiKeyAuthentication.TakesBasic(Request) ? "Basic realm=\"Noetrum\", charset=\"UTF-8\"" : "Bearer error=\"invalid_token\"";
        return Task.CompletedTask;
    }
}
