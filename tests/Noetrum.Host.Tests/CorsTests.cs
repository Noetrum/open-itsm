using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>Browser access from other websites only for admin-listed origins; the web app (same origin) never needs one.</summary>
public sealed class CorsTests : IDisposable
{
    private const string Allowed = "https://portal.example.com";

    private readonly NoetrumFactory _factory = new NoetrumFactory().WithAllowedOrigin(Allowed);
    private readonly HttpClient _client;

    public CorsTests() => _client = _factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static HttpRequestMessage Preflight(string origin, string path = "/api/v1/types/incident/items")
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization, content-type, idempotency-key");
        return request;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    [Fact]
    public async Task Preflight_from_a_listed_origin_is_answered_without_credentials()
    {
        var response = await _client.SendAsync(Preflight(Allowed), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(Allowed, Header(response, "Access-Control-Allow-Origin"));
        Assert.Contains("POST", Header(response, "Access-Control-Allow-Methods"), StringComparison.Ordinal);
        Assert.Contains("idempotency-key", Header(response, "Access-Control-Allow-Headers"), StringComparison.OrdinalIgnoreCase);
        Assert.Null(Header(response, "Access-Control-Allow-Credentials"));
    }

    [Theory]
    [InlineData("https://evil.example.com")]
    [InlineData("https://portal.example.com.evil.example")]
    [InlineData("http://portal.example.com")]
    [InlineData("null")]
    public async Task Unlisted_origins_get_no_cors_headers(string origin)
    {
        var preflight = await _client.SendAsync(Preflight(origin), Ct);
        var request = TestRequests.Get("/api/v1/me", "alice");
        request.Headers.Add("Origin", origin);
        var actual = await _client.SendAsync(request, Ct);

        Assert.Null(Header(preflight, "Access-Control-Allow-Origin"));
        Assert.Null(Header(actual, "Access-Control-Allow-Origin"));
        Assert.Contains("Origin", Header(actual, "Vary"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Listed_origins_still_need_a_token()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Add("Origin", Allowed);

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Responses_to_listed_origins_expose_the_api_headers()
    {
        var request = TestRequests.Get("/api/v1/me", "alice");
        request.Headers.Add("Origin", Allowed);

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Allowed, Header(response, "Access-Control-Allow-Origin"));
        Assert.Contains("Origin", Header(response, "Vary"), StringComparison.Ordinal);
        Assert.Contains("ETag", Header(response, "Access-Control-Expose-Headers"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cors_only_applies_to_the_api()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("Origin", Allowed);

        var response = await _client.SendAsync(request, Ct);

        Assert.Null(Header(response, "Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Same_origin_requests_never_consult_the_allow_list()
    {
        // If the lists can't be loaded, the web app (same origin) must keep working.
        using var factory = new NoetrumFactory().WithServices(services =>
        {
            services.RemoveAll<IAllowListStore>();
            services.AddSingleton<IAllowListStore, FailingStore>();
        });
        using var client = factory.CreateClient();
        var request = TestRequests.Get("/api/v1/me", "alice");
        request.Method = HttpMethod.Get;
        request.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(Header(response, "Access-Control-Allow-Origin"));
    }

    private sealed class FailingStore : IAllowListStore
    {
        public Task<AllowListSnapshot> LoadAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("allow lists unavailable");
    }
}
