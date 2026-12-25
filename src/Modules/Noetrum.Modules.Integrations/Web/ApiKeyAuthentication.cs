using System.Security.Claims;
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

    private const string BearerPrefix = "Bearer ";

    /// <summary>True when the request presents a Noetrum API key (<c>Authorization: Bearer nk_…</c>) rather than a token.</summary>
    public static bool IsApiKeyRequest(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Headers.Authorization is [{ } value]
            && value.StartsWith(BearerPrefix + ApiKeySecrets.Marker, StringComparison.Ordinal);
    }

    internal static string? PresentedKey(HttpRequest request) =>
        request.Headers.Authorization is [{ } value] && value.StartsWith(BearerPrefix, StringComparison.Ordinal) ? value[BearerPrefix.Length..].Trim() : null;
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
        if (presented is null || !presented.StartsWith(ApiKeySecrets.Marker, StringComparison.Ordinal))
        {
            return AuthenticateResult.NoResult();
        }

        if (!ApiKeySecrets.TryParse(presented, out var prefix, out var secret))
        {
            Log.ApiKeyRejected(Logger, "(malformed)", "the key is malformed");
            return AuthenticateResult.Fail(Invalid);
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

        var settings = securityOptions.CurrentValue;
        var claims = new List<Claim>
        {
            new(settings.SubjectClaimType, $"client:{key.ClientId}"),
            new("idtyp", "app"),
            new("name", key.Name),
            new(ApiKeyAuthentication.KeyPrefixClaimType, prefix),
        };

        // Under every configured client id claim, so the network check and resolver find it however they're set up.
        claims.AddRange(settings.ClientIdClaimTypes.Distinct(StringComparer.Ordinal).Select(type => new Claim(type, key.ClientId)));

        // A key with its own permissions narrows the client's, exactly like a down-scoped token.
        if (key.Permissions.Count > 0)
        {
            claims.Add(new Claim("scope", string.Join(' ', key.Permissions)));
        }

        Log.ApiKeyAccepted(Logger, key.ClientId, prefix);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, ApiKeyAuthentication.SchemeName, "name", "roles"));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, ApiKeyAuthentication.SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        return Task.CompletedTask;
    }
}
