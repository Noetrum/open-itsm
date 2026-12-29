using System.Net;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>Per-caller limits on /api: integration clients by client id, people by subject, everyone else by address.</summary>
public sealed class RateLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpRequestMessage AsClient(string clientId) =>
        TestRequests.Get("/api/v1/permissions", $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    [Fact]
    public async Task Integration_clients_are_limited_per_client_with_retry_after()
    {
        using var factory = new NoetrumFactory()
            .WithSetting("Integrations:RateLimits:ClientPerMinute", "2")
            .WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "127.0.0.1/32")
            .WithIntegrationClient("other-job", "roles.read").WithAllowedNetwork("other-job", "127.0.0.1/32");
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(AsClient("sync-job"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(AsClient("sync-job"), Ct)).StatusCode);
        var limited = await client.SendAsync(AsClient("sync-job"), Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var retryAfter = Assert.IsType<System.Net.Http.Headers.RetryConditionHeaderValue>(limited.Headers.RetryAfter);
        Assert.True(retryAfter.Delta?.TotalSeconds is > 0 and <= 60);
        Assert.Equal("Too many requests", (string?)JsonNode.Parse(await limited.Content.ReadAsStringAsync(Ct))!["title"]);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(AsClient("other-job"), Ct)).StatusCode);
    }

    [Fact]
    public async Task People_are_limited_per_person()
    {
        using var factory = new NoetrumFactory().WithSetting("Integrations:RateLimits:UserPerMinute", "1");
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(TestRequests.Get("/api/v1/me", "bob"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_calls_are_limited_per_address()
    {
        using var factory = new NoetrumFactory().WithSetting("Integrations:RateLimits:AnonymousPerMinute", "1");
        using var client = factory.CreateClient();
        HttpRequestMessage From(string address)
        {
            var request = TestRequests.Get("/api/v1/me");
            request.Headers.Add("X-Test-Remote-IP", address);
            return request;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(From("203.0.113.1"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(From("203.0.113.1"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(From("203.0.113.2"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_calls_from_one_ipv6_network_share_a_limit()
    {
        using var factory = new NoetrumFactory().WithSetting("Integrations:RateLimits:AnonymousPerMinute", "1");
        using var client = factory.CreateClient();
        async Task<HttpStatusCode> From(string address)
        {
            var request = TestRequests.Get("/api/v1/me");
            request.Headers.Add("X-Test-Remote-IP", address);
            return (await client.SendAsync(request, Ct)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await From("2001:db8:1:1::1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await From("2001:db8:1:1:ffff::2"));
        Assert.Equal(HttpStatusCode.Unauthorized, await From("2001:db8:1:2::1"));

        // An IPv4 address counts as itself, however the socket reports it.
        Assert.Equal(HttpStatusCode.Unauthorized, await From("::ffff:203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await From("203.0.113.1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await From("::ffff:203.0.113.2"));
    }

    [Fact]
    public async Task Limits_can_be_switched_off()
    {
        using var factory = new NoetrumFactory()
            .WithSetting("Integrations:RateLimits:Enabled", "false")
            .WithSetting("Integrations:RateLimits:UserPerMinute", "1");
        using var client = factory.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct)).StatusCode);
        }
    }

    [Fact]
    public void Limits_outside_the_allowed_range_fail_startup()
    {
        using var factory = new NoetrumFactory().WithSetting("Integrations:RateLimits:ClientPerMinute", "0");

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("RateLimits", error.ToString(), StringComparison.Ordinal);
    }
}
