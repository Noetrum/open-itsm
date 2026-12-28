using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Connectors.Graph;
using Noetrum.Connectors.Intune;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>What a sync that knows only part of an item needs from the CMDB, and the Intune connector against the real API with a stand-in for Graph.</summary>
public sealed class DeviceSyncTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string Tenant = "22222222-2222-2222-2222-222222222222";
    private const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";

    private static readonly string[][] BySerialNumber = [["serial_number"]];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public DeviceSyncTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        // Entra identifies people by "oid", so this host reads that claim, as the installation guide says.
        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Security:SubjectClaimType", "oid")
            .WithSetting("Security:BootstrapAdmins:0", "root-oid");
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, "root", claims: "oid=root-oid");

    private ApiClient Manager => new(_http!, "ci-manager", "itsm-cmdb-managers", "oid=ci-manager");

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<string> RegisterAsync(params string[] permissions)
    {
        var clientId = Unique("dev");
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return clientId;
    }

    private async Task<ApiClient> IntegrationAsync()
    {
        var clientId = await RegisterAsync("cmdb.manage");
        return new ApiClient(_http!, clientId, claims: $"idtyp=app;azp={clientId};oid={clientId}");
    }

    private static async Task<CiBatchUpsertResult> MergeAsync(ApiClient client, string externalId, object item, object? people = null)
    {
        var response = await client.PostAsync($"{Items}/external", new { mode = "Merge", issuer = Issuer, subjectClaim = "oid", items = new[] { new { externalId, item, people } } });
        return Assert.Single((await ReadAsync<CiBatchUpsertResponse>(response)).Items);
    }

    private Task<ConfigurationItemDto> ItemAsync(Guid id) => Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{id}");

    private async Task EditAsync(ConfigurationItemDto item, CiStatus status, object ext)
    {
        var etag = (await Manager.GetAsync($"{Items}/{item.Id}")).Headers.ETag!.ToString();
        await ReadAsync<JsonObject>(await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Id}", new { name = item.Name, description = "Spare charger in drawer 4", status, ext }, etag));
    }

    [Fact]
    public async Task A_merge_changes_only_what_it_names()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync();
        var created = await MergeAsync(client, "a", new { typeKey = "computer", name = "LT-1", ext = new { serial_number = "S1", model = "Old" } });
        Assert.Equal(CiBatchUpsertOutcome.Created, created.Outcome);
        await EditAsync(await ItemAsync(created.ItemId!.Value), CiStatus.Active, new { serial_number = "S1", model = "Old", asset_tag = "A-77" });

        await MergeAsync(client, "a", new { typeKey = "computer", name = "LT-1b", ext = new { serial_number = (string?)null, model = "New" } });

        var item = await ItemAsync(created.ItemId.Value);
        Assert.Equal(("LT-1b", "Spare charger in drawer 4"), (item.Name, item.Description));
        Assert.Equal(("New", "A-77", null), ((string?)item.Ext["model"], (string?)item.Ext["asset_tag"], (string?)item.Ext["serial_number"]));

        // The default is still to replace.
        await ReadAsync<CiBatchUpsertResponse>(await client.PostAsync($"{Items}/external", new { items = new[] { new { externalId = "a", item = new { typeKey = "computer", name = "LT-1b" } } } }));
        Assert.Null((await ItemAsync(created.ItemId.Value)).Ext["asset_tag"]);
    }

    [Fact]
    public async Task People_are_found_by_their_sign_in_and_unknown_ones_clear_the_field()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync();
        var ann = Unique("ann");
        var annId = await new ApiClient(_http!, "pairwise", claims: $"oid={ann};iss={Issuer}").PersonIdAsync();
        var item = new { typeKey = "computer", name = "LT-2" };

        var created = await MergeAsync(client, "p", item, new { used_by = ann });
        Assert.Equal(annId.ToString(), (string?)(await ItemAsync(created.ItemId!.Value)).Ext["used_by"]);
        await MergeAsync(client, "p", item);
        Assert.Equal(annId.ToString(), (string?)(await ItemAsync(created.ItemId.Value)).Ext["used_by"]);
        await MergeAsync(client, "p", item, new { used_by = "nobody" });
        Assert.Null((await ItemAsync(created.ItemId.Value)).Ext["used_by"]);

        var entry = new[] { new { externalId = "p", item, people = new { used_by = ann } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"{Items}/external", new { issuer = Issuer, subjectClaim = "sub", items = entry })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"{Items}/external", new { subjectClaim = "oid", items = entry })).StatusCode);
    }

    [Fact]
    public async Task A_missing_item_gets_its_status_back_unless_a_person_chose_another()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync();
        var other = await IntegrationAsync();
        var ids = new Dictionary<string, Guid>();
        foreach (var id in new[] { "back", "chosen", "retired" })
        {
            ids[id] = (await MergeAsync(client, id, new { typeKey = "computer", name = id })).ItemId!.Value;
        }

        await EditAsync(await ItemAsync(ids["retired"]), CiStatus.Retired, new { });
        async Task<ReportMissingItemsResponse> ReportAsync(ApiClient by, string? status = "Inactive") =>
            await ReadAsync<ReportMissingItemsResponse>(await by.PostAsync($"{Items}/external/missing", new { externalIds = ids.Keys, status }));

        // Another integration can't touch or see them.
        Assert.Equal((0, 3), ((await ReportAsync(other)).Marked, (await ReportAsync(other)).Failed.Count));
        Assert.Empty((await other.GetJsonAsync<SyncedItemPage>($"{Items}/external")).Items);

        Assert.Equal(3, (await ReportAsync(client)).Marked);
        Assert.Equal(3, (await ReportAsync(client)).AlreadyMissing);
        Assert.Equal([CiStatus.Inactive, CiStatus.Inactive, CiStatus.Retired], [(await ItemAsync(ids["back"])).Status, (await ItemAsync(ids["chosen"])).Status, (await ItemAsync(ids["retired"])).Status]);
        await EditAsync(await ItemAsync(ids["chosen"]), CiStatus.Retired, new { });

        foreach (var id in ids.Keys)
        {
            await MergeAsync(client, id, new { typeKey = "computer", name = id });
        }

        Assert.Equal([CiStatus.Active, CiStatus.Retired, CiStatus.Retired], [(await ItemAsync(ids["back"])).Status, (await ItemAsync(ids["chosen"])).Status, (await ItemAsync(ids["retired"])).Status]);
        var first = await client.GetJsonAsync<SyncedItemPage>($"{Items}/external?limit=2");
        var second = await client.GetJsonAsync<SyncedItemPage>($"{Items}/external?limit=2&after={first.Next}");
        Assert.Equal(["back", "chosen", "retired"], first.Items.Concat(second.Items).Select(i => i.ExternalId));
        Assert.All(first.Items, i => Assert.Null(i.MissingSince));
        Assert.Null(second.Next);

        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.GetAsync($"{Items}/external")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.PostAsync($"{Items}/external/missing", new { externalIds = ids.Keys })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"{Items}/external/missing", new { externalIds = ids.Keys, status = "Active" })).StatusCode);
    }

    [Fact]
    public async Task The_Intune_connector_syncs_devices_and_notices_what_is_gone()
    {
        _postgres.SkipIfUnavailable();
        // Nothing but cmdb.manage.
        var clientId = await RegisterAsync("cmdb.manage");
        var issued = await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Intune", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await ReadAsync<CreatedKey>(issued)).Key;
        var clientOptions = new NoetrumClientOptions { BaseUrl = _factory!.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var api = _factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(clientOptions)]);
        using var graph = new FakeGraph();
        var tenant = Options.Create(new TenantOptions { TenantId = Tenant, ClientId = "app", ClientSecret = "secret" });
        var sync = new DeviceSync(
            new GraphDeviceClient(graph, tenant, TimeProvider.System, NullLogger<GraphDeviceClient>.Instance), NoetrumClientFactory.Create(clientOptions, api),
            tenant, Options.Create(new IntuneOptions()), Options.Create(new Connectors.Intune.SyncOptions()), NullLogger<DeviceSync>.Instance);

        // One laptop was entered by hand, and hardware is recognised by its serial number.
        var ann = Guid.NewGuid();
        var annId = await new ApiClient(_http!, "pairwise-ann", claims: $"oid={ann};iss={Issuer}").PersonIdAsync();
        var prefix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var byHand = await ReadAsync<ConfigurationItemDto>(await Manager.PostAsync(Items, new { typeKey = "computer", name = "Ann's laptop", ext = new { serial_number = $"{prefix}-0", asset_tag = "A-1" } }));
        await ReadAsync<JsonObject>(await Manager.PutAsync("/api/v1/cmdb/identification-rules/hardware", new { rules = BySerialNumber }));

        graph.Devices = [.. Enumerable.Range(0, 120).Select(i => FakeGraph.Device($"id-{i}", $"{prefix}-{i}", i == 0 ? ann : null)), FakeGraph.Device("own", $"{prefix}-own", null, owner: "personal")];
        Assert.Equal(new SyncSummary(119, 1, 0, 0, 0, false), await sync.RunAsync(Ct));
        Assert.Equal(new SyncSummary(0, 0, 120, 0, 0, false), await sync.RunAsync(Ct));

        var matched = await ItemAsync(byHand.Id);
        Assert.Equal(("PC id-0", "A-1", annId.ToString()), (matched.Name, (string?)matched.Ext["asset_tag"], (string?)matched.Ext["used_by"]));

        // That laptop is wiped and enrolled again, under a new id, and another is gone.
        graph.Devices = [FakeGraph.Device("id-new", $"{prefix}-0", null), .. graph.Devices.Skip(2)];
        Assert.Equal(new SyncSummary(0, 0, 119, 0, 1, false), await sync.RunAsync(Ct));
        matched = await ItemAsync(byHand.Id);
        Assert.Equal(("PC id-new", null, CiStatus.Active), (matched.Name, (string?)matched.Ext["used_by"], matched.Status));

        // Most devices missing looks like a mistake, so nothing is marked.
        graph.Devices = [.. graph.Devices.Take(1)];
        Assert.Equal(new SyncSummary(0, 0, 1, 0, 0, true), await sync.RunAsync(Ct));
        Assert.All(graph.Requests, r => Assert.StartsWith("https://graph.microsoft.com/v1.0/deviceManagement/managedDevices?$select=id,", r, StringComparison.Ordinal));
    }

    private sealed class FakeGraph : HttpMessageHandler, IHttpClientFactory
    {
        public IReadOnlyList<object> Devices { get; set; } = [];

        public List<string> Requests { get; } = [];

        public static object Device(string id, string serial, Guid? user, string owner = "company") => new
        {
            id,
            userId = user?.ToString() ?? "",
            deviceName = $"PC {id}",
            managedDeviceOwnerType = owner,
            lastSyncDateTime = "2026-12-27T10:00:00Z",
            operatingSystem = "Windows",
            osVersion = "10.0.26100.1",
            serialNumber = serial,
            manufacturer = "Dell Inc.",
            model = "Latitude 7450",
            totalStorageSpaceInBytes = 511_000_000_000,
        };

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = "t", expires_in = 3600 }) });
            }

            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { value = Devices }) });
        }
    }
}
