using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Integrations;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Enrolling device agents: what an enrolment key and a device's own key can do, and how keys are replaced and stopped.</summary>
public sealed class AgentEnrolmentTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Agents = "/api/v1/discovery/agents";
    private const string Renew = "/api/v1/discovery/agents/renew";
    private const string Devices = "/api/v1/discovery/devices";
    private static readonly string[] OwnId = ["pc-1"];
    private static readonly string[] EnrolOnly = ["agents.enrol"];
    private static readonly string[] FleetPermissions = ["agents.enrol", "cmdb.discover"];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    public AgentEnrolmentTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Integrations:Agents:MaxPerClient", "3")
            .WithSetting("Integrations:RateLimits:AgentPerMinute", "20")
            .WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static string ClientPath(string clientId) => $"/api/v1/integrations/clients/{clientId}";

    /// <summary>A fleet and its enrolment key.</summary>
    private async Task<(string ClientId, string EnrolmentKey)> FleetAsync(params string[] permissions)
    {
        var clientId = $"fleet-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions.Length > 0 ? permissions : FleetPermissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return (clientId, await KeyAsync(clientId, EnrolOnly));
    }

    private async Task<string> KeyAsync(string clientId, string[]? permissions)
    {
        var response = await Root.PostAsync($"{ClientPath(clientId)}/api-keys", new { name = "Key", expiresAt = _time.GetUtcNow().AddDays(200), permissions });
        return (await ReadAsync<CreatedApiKeyDto>(response, HttpStatusCode.Created)).Key;
    }

    private async Task<HttpResponseMessage> SendAsync(string key, HttpMethod method, string url, object? body = null, string? from = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (from is not null)
        {
            request.Headers.Add("X-Test-Remote-IP", from);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await _http!.SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> TryEnrolAsync(string enrolmentKey, string externalId) =>
        SendAsync(enrolmentKey, HttpMethod.Post, Agents, new { externalId, name = $"pc {externalId}" });

    private async Task<string> EnrolAsync(string enrolmentKey, string externalId)
    {
        var response = await TryEnrolAsync(enrolmentKey, externalId);
        var issued = await ReadAsync<AgentKeyDto>(response);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.StartsWith("na_", issued.Key, StringComparison.Ordinal);
        Assert.Equal(externalId, issued.ExternalId);
        return issued.Key;
    }

    private Task<HttpResponseMessage> ReportAsync(string key, params string[] externalIds) =>
        SendAsync(key, HttpMethod.Post, Devices, new { devices = externalIds.Select(externalId => new { externalId, typeKey = "computer", name = externalId }) });

    private async Task<HttpStatusCode> ReportStatusAsync(string key, params string[] externalIds) => (await ReportAsync(key, externalIds)).StatusCode;

    private async Task<string> RenewAsync(string key) => (await ReadAsync<AgentKeyDto>(await SendAsync(key, HttpMethod.Post, Renew))).Key;

    private Task<EnrolledAgentPage> ListAsync(string clientId, string query = "") => Root.GetJsonAsync<EnrolledAgentPage>($"{ClientPath(clientId)}/agents{query}");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task An_enrolled_device_reports_itself_as_its_fleet()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        var key = await EnrolAsync(enrolmentKey, "pc-1");
        Assert.Equal(AgentStatus.Pending, Assert.Single((await ListAsync(clientId)).Items).Status);

        var result = Assert.Single((await ReadAsync<CiBatchUpsertResponse>(await ReportAsync(key, "pc-1"))).Items);

        Assert.True(result.Outcome == CiBatchUpsertOutcome.Created, string.Join(" ", result.Errors?.SelectMany(e => e.Value) ?? []));
        var item = await Root.GetJsonAsync<ConfigurationItemDto>($"/api/v1/cmdb/items/{result.ItemId}");
        Assert.Equal((clientId, "pc-1"), (item.ExternalSource, item.ExternalId));
        var listed = Assert.Single((await ListAsync(clientId)).Items);
        Assert.Equal((AgentStatus.Active, "pc pc-1"), (listed.Status, listed.Name));
    }

    [Fact]
    public async Task A_devices_key_reaches_no_other_device_and_no_other_endpoint()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync("agents.enrol", "cmdb.discover", "cmdb.read");
        var one = await EnrolAsync(enrolmentKey, "pc-1");
        var two = await EnrolAsync(enrolmentKey, "pc-2");
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(two, "pc-2"));

        Assert.Equal(HttpStatusCode.Forbidden, await ReportStatusAsync(one, "pc-2"));
        Assert.Equal(HttpStatusCode.Forbidden, await ReportStatusAsync(one, "pc-1", "pc-2"));
        Assert.Equal(HttpStatusCode.Forbidden, await ReportStatusAsync(one, "PC-1"));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(one, HttpMethod.Get, Devices)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(one, HttpMethod.Post, $"{Devices}/missing", new { externalIds = OwnId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await TryEnrolAsync(one, "pc-3")).StatusCode);
        foreach (var url in new[] { "/api/v1/cmdb/items", "/api/v1/me", "/api/v1/types", $"{ClientPath(clientId)}/agents" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(one, HttpMethod.Get, url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(one, "pc-1"));
    }

    [Fact]
    public async Task Only_a_key_limited_to_enrolling_can_enrol()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await TryEnrolAsync(await KeyAsync(clientId, null), "pc-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PostAsync(Agents, new { externalId = "pc-1", name = "pc" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await ReportStatusAsync(enrolmentKey, "pc-1"));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(enrolmentKey, HttpMethod.Post, Renew)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(await KeyAsync(clientId, null), HttpMethod.Post, Renew)).StatusCode);
        Assert.Empty((await ListAsync(clientId)).Items);

        foreach (var id in new[] { "", " pc", "a/b", "a\\b", "a\nb", new string('x', 201) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await TryEnrolAsync(enrolmentKey, id)).StatusCode);
        }
    }

    [Fact]
    public async Task Enrolling_again_replaces_a_key_only_until_it_is_used()
    {
        _postgres.SkipIfUnavailable();
        var (_, enrolmentKey) = await FleetAsync();
        var lost = await EnrolAsync(enrolmentKey, "pc-1");
        var received = await EnrolAsync(enrolmentKey, "pc-1");

        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(lost, "pc-1"));
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(received, "pc-1"));

        Assert.Equal(HttpStatusCode.Conflict, (await TryEnrolAsync(enrolmentKey, "pc-1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(received, "pc-1"));
    }

    [Fact]
    public async Task A_renewed_key_replaces_the_old_one_when_it_is_first_used()
    {
        _postgres.SkipIfUnavailable();
        var (_, enrolmentKey) = await FleetAsync();
        var first = await EnrolAsync(enrolmentKey, "pc-1");
        var lost = await RenewAsync(first);
        var second = await RenewAsync(first);

        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(first, "pc-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(lost, "pc-1"));
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(second, "pc-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(first, "pc-1"));
    }

    [Fact]
    public async Task A_key_that_was_not_renewed_expires_and_the_device_can_enrol_again()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        var key = await EnrolAsync(enrolmentKey, "pc-1");
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(key, "pc-1"));

        _time.Advance(TimeSpan.FromDays(90));

        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(key, "pc-1"));
        Assert.Equal(AgentStatus.Expired, Assert.Single((await ListAsync(clientId)).Items).Status);
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(await EnrolAsync(enrolmentKey, "pc-1"), "pc-1"));
        Assert.Equal(AgentStatus.Active, Assert.Single((await ListAsync(clientId)).Items).Status);
    }

    [Fact]
    public async Task Blocked_devices_stay_out_until_they_are_released()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync("agents.enrol", "cmdb.discover", "integrations.manage");
        var key = await EnrolAsync(enrolmentKey, "pc-1");
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(key, "pc-1"));
        var next = await RenewAsync(key);
        var path = $"{ClientPath(clientId)}/agents/{Assert.Single((await ListAsync(clientId)).Items).Id}";

        // The fleet's own credentials can't let a device back in.
        var self = await KeyAsync(clientId, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(self, HttpMethod.Delete, path)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Root.PostAsync($"{path}/block", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(key, "pc-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(next, "pc-1"));
        Assert.Equal(HttpStatusCode.Conflict, (await TryEnrolAsync(enrolmentKey, "pc-1")).StatusCode);
        _time.Advance(TimeSpan.FromDays(100));
        Assert.Equal(HttpStatusCode.Conflict, (await TryEnrolAsync(enrolmentKey, "pc-1")).StatusCode);
        Assert.Equal(AgentStatus.Blocked, Assert.Single((await ListAsync(clientId)).Items).Status);

        var (other, _) = await FleetAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await Root.DeleteAsync(path.Replace(clientId, other, StringComparison.Ordinal))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(await EnrolAsync(enrolmentKey, "pc-1"), "pc-1"));
    }

    [Fact]
    public async Task The_clients_permissions_networks_and_state_apply_to_its_devices()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        var key = await EnrolAsync(enrolmentKey, "pc-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(key, HttpMethod.Post, Devices, new { devices = Array.Empty<object>() }, from: "203.0.113.9")).StatusCode);

        var (_, noDiscovery) = await FleetAsync("agents.enrol");
        Assert.Equal(HttpStatusCode.Forbidden, await ReportStatusAsync(await EnrolAsync(noDiscovery, "pc-1"), "pc-1"));

        var read = await Root.GetAsync(ClientPath(clientId));
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, ClientPath(clientId), new { name = "Fleet", isEnabled = false }, read.Headers.ETag!.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(key, "pc-1"));

        read = await Root.GetAsync(ClientPath(clientId));
        Assert.Equal(HttpStatusCode.NoContent, (await Root.SendIfMatchAsync(HttpMethod.Delete, ClientPath(clientId), null, read.Headers.ETag!.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportStatusAsync(key, "pc-1"));
    }

    [Fact]
    public async Task A_fleet_has_a_limited_number_of_devices_and_lists_them_in_pages()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        foreach (var id in new[] { "a_1", "ab1", "c%1" })
        {
            await EnrolAsync(enrolmentKey, id);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await TryEnrolAsync(enrolmentKey, "d-1")).StatusCode);

        var first = await ListAsync(clientId, "?limit=2");
        var second = await ListAsync(clientId, $"?limit=2&after={first.Next}");
        Assert.Equal(["c%1", "ab1", "a_1"], first.Items.Concat(second.Items).Select(a => a.ExternalId));
        Assert.Null(second.Next);
        Assert.Equal("a_1", Assert.Single((await ListAsync(clientId, "?search=A_1")).Items).ExternalId);
        Assert.Equal(HttpStatusCode.BadRequest, (await Root.GetAsync($"{ClientPath(clientId)}/agents?limit=201")).StatusCode);
    }

    [Fact]
    public async Task One_device_cannot_use_up_the_others_rate_limit_or_read_their_stored_answers()
    {
        _postgres.SkipIfUnavailable();
        var (_, enrolmentKey) = await FleetAsync();
        var one = await EnrolAsync(enrolmentKey, "pc-1");
        var two = await EnrolAsync(enrolmentKey, "pc-2");

        var body = new { devices = new[] { new { externalId = "pc-1", typeKey = "computer", name = "pc" } } };
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(one, HttpMethod.Post, Devices, body, idempotencyKey: "same")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(two, HttpMethod.Post, Devices, body, idempotencyKey: "same")).StatusCode);

        var statuses = new List<HttpStatusCode>();
        // Two windows' worth, in case a new minute starts halfway.
        for (var i = 0; i < 41; i++)
        {
            statuses.Add((await SendAsync(one, HttpMethod.Get, Devices)).StatusCode);
        }

        Assert.DoesNotContain(HttpStatusCode.OK, statuses);
        Assert.Equal(HttpStatusCode.OK, await ReportStatusAsync(two, "pc-2"));
    }

    [Fact]
    public async Task Enrolments_are_audited_without_their_secrets()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        var key = await EnrolAsync(enrolmentKey, "pc-1");
        await RenewAsync(key);
        var agent = Assert.Single((await ListAsync(clientId)).Items);

        var audit = (await Root.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=integrations.agent&entityId={agent.Id}")).Items;

        Assert.Equal(new[] { $"agent:{agent.Id}", $"client:{clientId}" }, audit.Select(e => e.ActorId).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(audit.SelectMany(e => e.Changes), c => c.Path.Contains("hash", StringComparison.OrdinalIgnoreCase));
    }
}
