using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Testing;

/// <summary>
/// Authenticates from test headers so tests don't need a real identity provider:
/// <c>X-Test-Subject</c>, <c>X-Test-Groups</c> (comma-separated) and <c>X-Test-Claims</c> (<c>type=value;...</c>).
/// </summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string SubjectHeader = "X-Test-Subject";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SubjectHeader, out var subject))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new("sub", subject.ToString()) };

        claims.AddRange(Request.Headers["X-Test-Groups"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(g => new Claim("groups", g)));

        claims.AddRange(Request.Headers["X-Test-Claims"].ToString()
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Select(parts => new Claim(parts[0], parts[1])));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, "name", "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}

public static class TestRequests
{
    public static HttpRequestMessage Get(string url, string? subject = null, string? groups = null, string? claims = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (subject is not null)
        {
            request.Headers.Add("X-Test-Subject", subject);
        }

        if (groups is not null)
        {
            request.Headers.Add("X-Test-Groups", groups);
        }

        if (claims is not null)
        {
            request.Headers.Add("X-Test-Claims", claims);
        }

        return request;
    }
}
