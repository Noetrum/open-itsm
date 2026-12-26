using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Integrations;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Admin-managed allow lists end to end: CRUD, guardrails, immediate effect and the audit trail.</summary>
public sealed class IntegrationsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public IntegrationsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Service(string clientId, string roles) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId};roles={roles}");

    private static string UniqueOrigin() => $"https://portal-{Guid.NewGuid():N}.example.com";

    private static string UniqueClient() => $"client-{Guid.NewGuid():N}";

    private async Task<AllowedOriginDto> AddOriginAsync(string origin)
    {
        var response = await Root.PostAsync("/api/v1/integrations/allowed-origins", new { origin, description = "Partner portal" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AllowedOriginDto>(ApiClient.Json, Ct))!;
    }

    private async Task<AllowedNetworkDto> AddNetworkAsync(string clientId, string network)
    {
        var response = await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AllowedNetworkDto>(ApiClient.Json, Ct))!;
    }

    private async Task<string?> PreflightAllowOriginAsync(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/me");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        var response = await _http!.SendAsync(request, Ct);
        return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? values.Single() : null;
    }

    [Fact]
    public async Task Allowed_origins_are_canonical_and_take_effect_immediately()
    {
        _postgres.SkipIfUnavailable();
        var origin = UniqueOrigin();
        Assert.Null(await PreflightAllowOriginAsync(origin));

        var added = await AddOriginAsync(origin.ToUpperInvariant().Replace("HTTPS", "https", StringComparison.Ordinal) + ":443/");

        Assert.Equal(origin, added.Origin);
        Assert.Equal(origin, await PreflightAllowOriginAsync(origin));
        Assert.Contains(await Root.GetJsonAsync<List<AllowedOriginDto>>("/api/v1/integrations/allowed-origins"), o => o.Id == added.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"/api/v1/integrations/allowed-origins/{added.Id}")).StatusCode);
        Assert.Null(await PreflightAllowOriginAsync(origin));
        Assert.Equal(HttpStatusCode.NotFound, (await Root.DeleteAsync($"/api/v1/integrations/allowed-origins/{added.Id}")).StatusCode);
    }

    [Fact]
    public async Task Duplicate_origins_conflict()
    {
        _postgres.SkipIfUnavailable();
        var origin = UniqueOrigin();
        await AddOriginAsync(origin);

        var response = await Root.PostAsync("/api/v1/integrations/allowed-origins", new { origin = origin + "/" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("http://portal.example.com")]
    [InlineData("https://*.example.com")]
    [InlineData("https://portal.example.com/app")]
    [InlineData("")]
    public async Task Unsafe_origins_are_rejected(string origin)
    {
        _postgres.SkipIfUnavailable();

        var response = await Root.PostAsync("/api/v1/integrations/allowed-origins", new { origin });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("agent-1", "itsm-agents")]
    [InlineData("auditor-1", "itsm-auditors")]
    [InlineData("cfg-1", "itsm-config-admins")]
    [InlineData("desk-1", "itsm-desk-managers")]
    public async Task Only_integration_admins_manage_allow_lists(string subject, string groups)
    {
        _postgres.SkipIfUnavailable();
        var user = new ApiClient(_http!, subject, groups);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/integrations/allowed-origins")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync("/api/v1/integrations/allowed-origins", new { origin = UniqueOrigin() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/integrations/allowed-networks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync("/api/v1/integrations/allowed-networks", new { clientId = "x", network = "0.0.0.0/0" })).StatusCode);
    }

    [Fact]
    public async Task Network_rules_admit_and_then_cut_off_an_integration_immediately()
    {
        _postgres.SkipIfUnavailable();
        var clientId = UniqueClient();
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "roles.read");
        var service = Service(clientId, "roles.read");
        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync("/api/v1/permissions")).StatusCode);

        var rule = await AddNetworkAsync(clientId, "127.0.0.1");
        Assert.Equal("127.0.0.1/32", rule.Network);
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync("/api/v1/permissions")).StatusCode);

        var listed = await Root.GetJsonAsync<List<AllowedNetworkDto>>($"/api/v1/integrations/allowed-networks?clientId={clientId}");
        Assert.Equal([rule.Id], listed.Select(n => n.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"/api/v1/integrations/allowed-networks/{rule.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync("/api/v1/permissions")).StatusCode);
    }

    [Fact]
    public async Task Networks_with_host_bits_are_rejected_with_a_suggestion()
    {
        _postgres.SkipIfUnavailable();

        var response = await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId = UniqueClient(), network = "10.1.2.3/16" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("10.1.0.0/16", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_integration_cannot_change_its_own_network_list()
    {
        _postgres.SkipIfUnavailable();
        var clientId = UniqueClient();
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "integrations.manage");
        var own = await AddNetworkAsync(clientId, "127.0.0.1/32");
        var admin = Service(clientId, "integrations.manage");

        var widen = await admin.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "0.0.0.0/0" });
        var widenByGuidCase = await admin.PostAsync("/api/v1/integrations/allowed-networks", new { clientId = clientId.ToUpperInvariant(), network = "0.0.0.0/0" });
        var remove = await admin.DeleteAsync($"/api/v1/integrations/allowed-networks/{own.Id}");
        var other = await admin.PostAsync("/api/v1/integrations/allowed-networks", new { clientId = UniqueClient(), network = "203.0.113.0/24" });

        Assert.Equal(HttpStatusCode.Forbidden, widen.StatusCode);
        // Not a GUID, so the upper-cased id is a different client; that one is allowed.
        Assert.Equal(HttpStatusCode.Created, widenByGuidCase.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task Guid_client_ids_match_in_any_case()
    {
        _postgres.SkipIfUnavailable();
        var clientId = Guid.NewGuid();
        await IntegrationClientSetup.RegisterAsync(Root, clientId.ToString("D").ToUpperInvariant(), "roles.read");
        await AddNetworkAsync(clientId.ToString("D").ToUpperInvariant(), "127.0.0.1/32");

        var response = await Service(clientId.ToString("D"), "roles.read").GetAsync("/api/v1/permissions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Rejected_integration_calls_reserve_no_idempotency_key()
    {
        _postgres.SkipIfUnavailable();
        var clientId = UniqueClient();
        var key = Guid.NewGuid().ToString();
        var body = new { origin = UniqueOrigin() };
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "integrations.manage");

        var service = Service(clientId, "integrations.manage");

        var rejected = await service.PostAsync("/api/v1/integrations/allowed-origins", body, key);
        await AddNetworkAsync(clientId, "127.0.0.1/32");
        var accepted = await service.PostAsync("/api/v1/integrations/allowed-origins", body, key);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        Assert.False(accepted.Headers.Contains("Idempotent-Replayed"));
    }

    [Fact]
    public async Task Changes_are_audited()
    {
        _postgres.SkipIfUnavailable();
        var origin = UniqueOrigin();
        var clientId = UniqueClient();
        await AddOriginAsync(origin);
        await AddNetworkAsync(clientId, "198.51.100.0/24");
        var auditor = new ApiClient(_http!, "auditor-1", "itsm-auditors");

        var origins = await auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=integrations.allowed_origin&limit=100");
        var networks = await auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=integrations.allowed_network&limit=100");

        Assert.Contains(origins.Items, e => e.Action.ToString() == "Created" && e.Changes.Any(c => c.Path == "origin" && c.New!.GetValue<string>() == origin));
        Assert.Contains(networks.Items, e => e.Action.ToString() == "Created" && e.Changes.Any(c => c.Path == "clientId" && c.New!.GetValue<string>() == clientId));
    }
}
