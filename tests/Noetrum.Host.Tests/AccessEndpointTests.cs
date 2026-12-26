using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Access;

using Noetrum.Testing;

namespace Noetrum.Host.Tests;

public sealed class AccessEndpointTests(NoetrumFactory factory) : IClassFixture<NoetrumFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Liveness_is_anonymous()
    {
        var response = await _client.SendAsync(TestRequests.Get("/health/live"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_fails_without_a_database_and_reveals_no_details()
    {
        var response = await _client.SendAsync(TestRequests.Get("/health/ready"), Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/roles")]
    [InlineData("/api/v1/permissions")]
    public async Task Api_rejects_anonymous_callers(string url)
    {
        var response = await _client.SendAsync(TestRequests.Get(url), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task New_user_sees_only_self_service()
    {
        var response = await _client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct);
        response.EnsureSuccessStatusCode();
        var me = await response.Content.ReadFromJsonAsync<MeResponse>(Ct);

        Assert.Equal("alice", me!.Subject);
        Assert.Equal(["self_service"], me.Roles);
        Assert.Contains(me.Permissions, p => p.Permission == "workitems.read" && p.Scopes.SequenceEqual(["Own"]));
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Forbidden)]
    [InlineData("itsm-agents", HttpStatusCode.Forbidden)]
    [InlineData("itsm-auditors", HttpStatusCode.OK)]
    public async Task Permissions_endpoint_requires_roles_read(string? groups, HttpStatusCode expected)
    {
        var response = await _client.SendAsync(TestRequests.Get("/api/v1/permissions", "bob", groups), Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    // Listing roles reads custom roles from the database; see the integration tests.
    [Fact]
    public async Task Permissions_endpoint_flags_privileged_permissions()
    {
        var response = await _client.SendAsync(TestRequests.Get("/api/v1/permissions", "carol", "itsm-auditors"), Ct);
        var permissions = await response.Content.ReadFromJsonAsync<List<PermissionDto>>(Ct);

        Assert.Contains(permissions!, p => p.Name == "roles.assign" && p.IsPrivileged);
        Assert.Contains(permissions!, p => p.Name == "workitems.read" && !p.IsPrivileged);
    }

    [Fact]
    public async Task Service_principal_without_explicit_grant_is_forbidden()
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("svc-sync", "workitems.read").WithAllowedNetwork("svc-sync", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(
            TestRequests.Get("/api/v1/permissions", "svc-sync", claims: "idtyp=app;azp=svc-sync;roles=workitems.read"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Token_claims_cannot_widen_a_client()
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("svc-sync", "workitems.read").WithAllowedNetwork("svc-sync", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(
            TestRequests.Get("/api/v1/permissions", "svc-sync", claims: "idtyp=app;azp=svc-sync;roles=roles.read system.manage"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Token_claims_can_narrow_a_client()
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("svc-audit", "roles.read", "audit.read").WithAllowedNetwork("svc-audit", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var narrowed = await client.SendAsync(TestRequests.Get("/api/v1/permissions", "svc-audit", claims: "idtyp=app;azp=svc-audit;scope=audit.read"), Ct);
        var full = await client.SendAsync(TestRequests.Get("/api/v1/permissions", "svc-audit", claims: "idtyp=app;azp=svc-audit"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, narrowed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
    }

    [Fact]
    public async Task Service_principal_with_explicit_grant_is_allowed()
    {
        using var factory = new NoetrumFactory().WithIntegrationClient("svc-audit", "roles.read").WithAllowedNetwork("svc-audit", "127.0.0.1/32");
        using var client = factory.CreateClient();

        var response = await client.SendAsync(
            TestRequests.Get("/api/v1/permissions", "svc-audit", claims: "idtyp=app;azp=svc-audit;roles=roles.read"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Api_responses_carry_security_headers()
    {
        var response = await _client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Api_docs_are_not_exposed_by_default()
    {
        var response = await _client.SendAsync(TestRequests.Get("/openapi/v1.json"), Ct);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
