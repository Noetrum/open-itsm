using System.Net;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>Service principals must be registered clients calling from their allowed networks; people are never affected.</summary>
public sealed class ClientNetworkTests
{
    private const string Claims = "idtyp=app;azp=sync-job;roles=roles.read";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpRequestMessage AsService(string? remoteAddress = null, string claims = Claims, string? forwardedFor = null)
    {
        var request = TestRequests.Get("/api/v1/permissions", "svc-sync", claims: claims);
        if (remoteAddress is not null)
        {
            request.Headers.Add("X-Test-Remote-IP", remoteAddress);
        }

        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return request;
    }

    [Fact]
    public async Task Service_principal_with_no_allowed_networks_is_rejected()
    {
        using var factory = new NoetrumFactory();
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("Network not allowed", (string?)problem["title"]);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("198.51.100.7", HttpStatusCode.OK)]
    [InlineData("198.51.100.250", HttpStatusCode.OK)]
    [InlineData("::ffff:198.51.100.7", HttpStatusCode.OK)]
    [InlineData("198.51.101.7", HttpStatusCode.Forbidden)]
    [InlineData("127.0.0.1", HttpStatusCode.Forbidden)]
    [InlineData("2001:db8::1", HttpStatusCode.Forbidden)]
    public async Task Service_principal_is_allowed_only_from_its_networks(string remoteAddress, HttpStatusCode expected)
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "198.51.100.0/24");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(remoteAddress), Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Unregistered_client_is_rejected_even_from_an_allowed_network()
    {
        using var factory = new NoetrumFactory().WithAllowedNetwork("sync-job", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("Integration client not registered", (string?)problem["title"]);
    }

    [Fact]
    public async Task Another_clients_network_does_not_count()
    {
        using var factory = new NoetrumFactory().WithAllowedNetwork("other-job", "127.0.0.1/32");
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(AsService(), Ct)).StatusCode);
    }

    [Fact]
    public async Task Service_principal_token_without_a_client_id_is_rejected()
    {
        using var factory = new NoetrumFactory().WithAllowedNetwork("svc-sync", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(claims: "idtyp=app;roles=roles.read"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("client_id")]
    [InlineData("appid")]
    public async Task Client_id_is_read_from_any_standard_claim(string claimType)
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(claims: $"idtyp=app;{claimType}=sync-job;roles=roles.read"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("203.0.113.50")]
    public async Task People_are_not_subject_to_network_rules(string remoteAddress)
    {
        using var factory = new NoetrumFactory();
        using var client = factory.CreateClient();
        var request = TestRequests.Get("/api/v1/me", "alice");
        request.Headers.Add("X-Test-Remote-IP", remoteAddress);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Forwarded_for_is_ignored_unless_the_proxy_is_trusted()
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "198.51.100.0/24");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(forwardedFor: "198.51.100.7"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.0/8")]
    public async Task Forwarded_for_from_a_trusted_proxy_identifies_the_caller(string trustedProxy)
    {
        using var factory = new NoetrumFactory()
            .WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "198.51.100.0/24")
            .WithSetting("ForwardedHeaders:TrustedProxies:0", trustedProxy);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(AsService(forwardedFor: "198.51.100.7"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(AsService(forwardedFor: "203.0.113.9"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Untrusted_proxies_cannot_spoof_an_allowed_address()
    {
        using var factory = new NoetrumFactory()
            .WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "198.51.100.0/24")
            .WithSetting("ForwardedHeaders:TrustedProxies:0", "10.0.0.1");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(AsService(remoteAddress: "203.0.113.9", forwardedFor: "198.51.100.7"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Only_the_rightmost_hop_is_believed_by_default()
    {
        using var factory = new NoetrumFactory()
            .WithIntegrationClient("sync-job", "roles.read").WithAllowedNetwork("sync-job", "198.51.100.0/24")
            .WithSetting("ForwardedHeaders:TrustedProxies:0", "127.0.0.1");
        using var client = factory.CreateClient();

        // The client prepended an allowed address; the proxy appended the real one.
        var response = await client.SendAsync(AsService(forwardedFor: "198.51.100.7, 203.0.113.9"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
