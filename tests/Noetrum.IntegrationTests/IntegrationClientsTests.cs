using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Integrations;
using Noetrum.Persistence.Auditing;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Integration clients and API keys against real Postgres: separation of duties between Integration and
/// Security Admins, key lifecycle, narrowing, self-change guards and auditing.
/// </summary>
public sealed class IntegrationClientsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    public IntegrationClientsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static readonly string[] WorkitemsReadRolesRead = ["workitems.read", "roles.read"];

    private static readonly string[] Everything = ["everything"];

    private static readonly string[] IntegrationsManage = ["integrations.manage"];

    private static readonly string[] RolesRead = ["roles.read"];

    private static readonly string[] RolesReadIntegrationsManage = ["roles.read", "integrations.manage"];

    private static readonly string[] AuditRead = ["audit.read"];

    private static readonly string[] SystemManage = ["system.manage"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient IntegrationAdmin => new(_http!, "int-admin");

    private ApiClient SecurityAdmin => new(_http!, "sec-admin");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private ApiClient Token(string clientId) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    private static string UniqueClient() => $"client-{Guid.NewGuid():N}";

    private static string ClientPath(string clientId) => $"/api/v1/integrations/clients/{clientId}";

    private async Task<string> RegisterAsync(params string[] permissions)
    {
        var clientId = UniqueClient();
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        var network = await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" });
        Assert.Equal(HttpStatusCode.Created, network.StatusCode);
        return clientId;
    }

    private static async Task<CreatedApiKeyDto> IssueKeyAsync(ApiClient by, string clientId, object? body = null)
    {
        var response = await by.PostAsync($"{ClientPath(clientId)}/api-keys", body ?? new { name = "Nightly sync", expiresAt = DateTimeOffset.UtcNow.AddDays(30) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<CreatedApiKeyDto>(ApiClient.Json, Ct))!;
    }

    private async Task<HttpResponseMessage> WithKeyAsync(string key, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return await _http!.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Integration_admins_register_clients_and_security_admins_grant_their_permissions()
    {
        _postgres.SkipIfUnavailable();
        await RoleSetup.AssignAsync(Root, IntegrationAdmin, "integration_admin");
        await RoleSetup.AssignAsync(Root, SecurityAdmin, "security_admin");
        var clientId = UniqueClient();

        var created = await IntegrationAdmin.PostAsync("/api/v1/integrations/clients", new { clientId, name = "Asset sync", rateLimitPerMinute = 100 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var client = (await created.Content.ReadFromJsonAsync<IntegrationClientDto>(ApiClient.Json, Ct))!;
        Assert.Empty(client.Permissions);
        Assert.Equal(100, client.RateLimitPerMinute);

        var path = $"{ClientPath(clientId)}/permissions";
        Assert.Equal(HttpStatusCode.Forbidden, (await IntegrationAdmin.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SecurityAdmin.GetAsync(ClientPath(clientId))).StatusCode);

        var read = await SecurityAdmin.GetAsync(path);
        var granted = await SecurityAdmin.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = WorkitemsReadRolesRead }, read.Headers.ETag!.ToString());
        var stale = await SecurityAdmin.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = Array.Empty<string>() }, read.Headers.ETag!.ToString());
        var unknown = await SecurityAdmin.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = Everything }, granted.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        Assert.Equal(["roles.read", "workitems.read"], (await granted.Content.ReadFromJsonAsync<ClientPermissionsDto>(ApiClient.Json, Ct))!.Permissions);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await SecurityAdmin.PutAsync(path, new { permissions = Array.Empty<string>() })).StatusCode);
    }

    [Fact]
    public async Task Privileged_permissions_need_assign_privileged_to_grant_or_to_issue_keys_for()
    {
        _postgres.SkipIfUnavailable();
        await RoleSetup.AssignAsync(Root, IntegrationAdmin, "integration_admin");
        var grantorRole = $"grantor_{Guid.NewGuid():N}"[..24];
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/roles", new { key = grantorRole, name = "Grantor", grants = new[] { new { permission = "roles.assign", scope = "All" } } })).StatusCode);
        var grantor = new ApiClient(_http!, "grantor");
        await RoleSetup.AssignAsync(Root, grantor, grantorRole);
        var clientId = await RegisterAsync();
        var path = $"{ClientPath(clientId)}/permissions";

        var read = await grantor.GetAsync(path);
        var privileged = await grantor.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = IntegrationsManage }, read.Headers.ETag!.ToString());
        var ordinary = await grantor.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = RolesRead }, read.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, privileged.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ordinary.StatusCode);

        var byRoot = await Root.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = RolesReadIntegrationsManage }, ordinary.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, byRoot.StatusCode);

        // Whoever holds a key can use it, so a key carrying a privileged permission needs the same right to issue.
        var keyRequest = new { name = "Privileged", expiresAt = DateTimeOffset.UtcNow.AddDays(7) };
        Assert.Equal(HttpStatusCode.Forbidden, (await IntegrationAdmin.PostAsync($"{ClientPath(clientId)}/api-keys", keyRequest)).StatusCode);
        await IssueKeyAsync(IntegrationAdmin, clientId, new { name = "Read only", expiresAt = DateTimeOffset.UtcNow.AddDays(7), permissions = RolesRead });
        await IssueKeyAsync(Root, clientId, keyRequest);
    }

    [Fact]
    public async Task Api_keys_authenticate_as_their_client_until_revoked()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read");
        var issued = await IssueKeyAsync(Root, clientId);

        Assert.StartsWith("nk_" + issued.ApiKey.Prefix + "_", issued.Key, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);

        var listed = await Root.GetJsonAsync<List<ApiKeyDto>>($"{ClientPath(clientId)}/api-keys");
        var listedKey = Assert.Single(listed);
        Assert.Equal((issued.ApiKey.Id, ApiKeyStatus.Active), (listedKey.Id, listedKey.Status));
        Assert.DoesNotContain(issued.Key[(4 + issued.ApiKey.Prefix.Length)..], await (await Root.GetAsync($"{ClientPath(clientId)}/api-keys")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var tampered = issued.Key[..^1] + (issued.Key[^1] == 'A' ? 'B' : 'A');
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync(tampered, "/api/v1/permissions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync("nk_not-a-key", "/api/v1/permissions")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"{ClientPath(clientId)}/api-keys/{issued.ApiKey.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);
        Assert.Equal(ApiKeyStatus.Revoked, Assert.Single(await Root.GetJsonAsync<List<ApiKeyDto>>($"{ClientPath(clientId)}/api-keys")).Status);
    }

    [Fact]
    public async Task Expired_keys_stop_working()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read");
        var issued = await IssueKeyAsync(Root, clientId, new { name = "Short", expiresAt = _time.GetUtcNow().AddDays(1) });
        Assert.Equal(HttpStatusCode.OK, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);

        _time.Advance(TimeSpan.FromDays(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);
        Assert.Equal(ApiKeyStatus.Expired, Assert.Single(await Root.GetJsonAsync<List<ApiKeyDto>>($"{ClientPath(clientId)}/api-keys")).Status);
    }

    [Fact]
    public async Task Keys_must_expire_within_a_year()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read");
        var path = $"{ClientPath(clientId)}/api-keys";

        Assert.Equal(HttpStatusCode.BadRequest, (await Root.PostAsync(path, new { name = "Forever" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Root.PostAsync(path, new { name = "Too long", expiresAt = DateTimeOffset.UtcNow.AddDays(400) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Root.PostAsync(path, new { name = "Past", expiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) })).StatusCode);
        await IssueKeyAsync(Root, clientId, new { name = "Year", expiresAt = DateTimeOffset.UtcNow.AddDays(364) });
    }

    [Fact]
    public async Task A_key_can_narrow_but_not_widen_its_client()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read", "audit.read");

        var auditOnly = await IssueKeyAsync(Root, clientId, new { name = "Audit export", expiresAt = DateTimeOffset.UtcNow.AddDays(7), permissions = AuditRead });
        var widened = await Root.PostAsync($"{ClientPath(clientId)}/api-keys", new { name = "Wider", expiresAt = DateTimeOffset.UtcNow.AddDays(7), permissions = SystemManage });

        Assert.Equal(HttpStatusCode.OK, (await WithKeyAsync(auditOnly.Key, "/api/v1/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WithKeyAsync(auditOnly.Key, "/api/v1/permissions")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
    }

    [Fact]
    public async Task Disabling_a_client_stops_its_tokens_and_keys_at_once()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read");
        var issued = await IssueKeyAsync(Root, clientId);
        Assert.Equal(HttpStatusCode.OK, (await Token(clientId).GetAsync("/api/v1/permissions")).StatusCode);

        var read = await Root.GetAsync(ClientPath(clientId));
        var disabled = await Root.SendIfMatchAsync(HttpMethod.Put, ClientPath(clientId), new { name = "Asset sync", isEnabled = false }, read.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Token(clientId).GetAsync("/api/v1/permissions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);
    }

    [Fact]
    public async Task Unregistered_clients_get_nothing_even_with_permission_claims_and_an_allowed_network()
    {
        _postgres.SkipIfUnavailable();
        var clientId = UniqueClient();
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);

        var response = await new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId};roles=roles.read system.manage").GetAsync("/api/v1/permissions");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task An_integration_cannot_change_its_own_client_or_issue_itself_keys()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("integrations.manage");
        var self = Token(clientId);

        var read = await self.GetAsync(ClientPath(clientId));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var update = await self.SendIfMatchAsync(HttpMethod.Put, ClientPath(clientId), new { name = "Renamed", rateLimitPerMinute = 1_000_000 }, read.Headers.ETag!.ToString());
        var key = await self.PostAsync($"{ClientPath(clientId)}/api-keys", new { name = "Mine", expiresAt = DateTimeOffset.UtcNow.AddDays(7) });

        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, key.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await self.PostAsync("/api/v1/integrations/clients", new { clientId = UniqueClient(), name = "Another" })).StatusCode);
    }

    [Fact]
    public async Task Changes_made_with_a_key_are_audited_as_the_client_and_secrets_never_are()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("integrations.manage");
        var issued = await IssueKeyAsync(Root, clientId);
        var origin = $"https://portal-{Guid.NewGuid():N}.example.com";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integrations/allowed-origins") { Content = JsonContent.Create(new { origin }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.Key);
        Assert.Equal(HttpStatusCode.Created, (await _http!.SendAsync(request, Ct)).StatusCode);

        var originAudit = await Auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=integrations.allowed_origin");
        var entry = Assert.Single(originAudit.Items, e => e.Changes.Any(c => c.Path == "origin" && c.New?.ToString() == origin));
        Assert.Equal(($"client:{clientId}", AuditActorKind.Service), (entry.ActorId, entry.ActorKind));

        var keyAudit = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=integrations.api_key&entityId={issued.ApiKey.Id}");
        var created = Assert.Single(keyAudit.Items);
        Assert.Contains(created.Changes, c => c.Path == "prefix");
        Assert.DoesNotContain(created.Changes, c => c.Path.Contains("secret", StringComparison.OrdinalIgnoreCase));

        var clientAudit = await Auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=integrations.client");
        Assert.Contains(clientAudit.Items, e => e.Changes.Any(c => c.Path == "permissions" && c.New?.ToJsonString().Contains("integrations.manage", StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task Deleting_a_client_removes_its_keys_and_networks()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync("roles.read");
        var issued = await IssueKeyAsync(Root, clientId);

        var read = await Root.GetAsync(ClientPath(clientId));
        Assert.Equal(HttpStatusCode.NoContent, (await Root.SendIfMatchAsync(HttpMethod.Delete, ClientPath(clientId), null, read.Headers.ETag!.ToString())).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync(ClientPath(clientId))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKeyAsync(issued.Key, "/api/v1/permissions")).StatusCode);
        Assert.Empty(await Root.GetJsonAsync<List<AllowedNetworkDto>>($"/api/v1/integrations/allowed-networks?clientId={clientId}"));
    }
}
