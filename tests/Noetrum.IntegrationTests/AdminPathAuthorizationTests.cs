using System.Net;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Admin paths that must not widen what a holder of a narrower permission, or an integration, can change.</summary>
public sealed class AdminPathAuthorizationTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public AdminPathAuthorizationTests(PostgresFixture postgres)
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

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private async Task<ApiClient> IntegrationAsync(params string[] permissions)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    [Fact]
    public async Task Importing_rules_in_a_package_needs_rules_manage()
    {
        _postgres.SkipIfUnavailable();
        var importer = await IntegrationAsync("metadata.manage");
        var withRule = JsonNode.Parse("""
            {"formatVersion": 1, "types": [{"key": "incident", "rules": [{"ruleKey": "no_checks", "kind": "Validation", "isDisabled": true}]}]}
            """)!;
        Assert.Equal(HttpStatusCode.Forbidden, (await importer.PostAsync("/api/v1/metadata/package/import?dryRun=true", withRule)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await importer.PostAsync("/api/v1/metadata/package/import", withRule)).StatusCode);

        var listOnly = JsonNode.Parse($$"""
            {"formatVersion": 1, "valueLists": [{"key": "{{$"pkg_{Guid.NewGuid():N}"[..20]}}", "name": "Sites", "items": [{"key": "hq", "label": "HQ"}]}]}
            """)!;
        Assert.Equal(HttpStatusCode.OK, (await importer.PostAsync("/api/v1/metadata/package/import?dryRun=true", listOnly)).StatusCode);
    }

    [Fact]
    public async Task Integrations_cannot_change_approval_policies()
    {
        _postgres.SkipIfUnavailable();
        var integration = await IntegrationAsync("approvals.manage");
        Assert.Equal(HttpStatusCode.OK, (await integration.GetAsync("/api/v1/approval-policies")).StatusCode);
        var stages = new[] { new { key = "cab", name = "CAB", source = "AssignmentGroup" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await integration.PostAsync("/api/v1/approval-policies", new { key = "sneaky", name = "Sneaky", changeType = "normal", stages })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await integration.SendIfMatchAsync(HttpMethod.Delete, "/api/v1/approval-policies/normal_change", null, "\"1\"")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await integration.SendIfMatchAsync(HttpMethod.Put, "/api/v1/approval-policies/normal_change", new { name = "Normal", stages }, "\"1\"")).StatusCode);
    }

    [Fact]
    public async Task People_cannot_send_alerts()
    {
        _postgres.SkipIfUnavailable();
        var person = new ApiClient(_http!, $"alert-person-{Guid.NewGuid():N}"[..24]);
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsync("/api/v1/alerts/generic", new { title = "x" })).StatusCode);
    }
}
