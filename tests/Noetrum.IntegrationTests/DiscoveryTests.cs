using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>The protocol of collectors and agents: what they can report, and that they can do nothing else.</summary>
public sealed class DiscoveryTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string Devices = "/api/v1/discovery/devices";
    private static readonly string[][] BySerial = [["serial_number"]];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public DiscoveryTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "disc-manager", "itsm-cmdb-managers");

    private ApiClient ConfigAdmin => new(_http!, "disc-config", "itsm-config-admins");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private static string[] Ids(params string[] ids) => ids;

    private async Task<ApiClient> RegisterAsync(params string[] permissions)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    private Task<ApiClient> CollectorAsync() => RegisterAsync("cmdb.discover");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task<IReadOnlyList<CiBatchUpsertResult>> ReportAsync(ApiClient collector, params object[] devices) =>
        (await ReadAsync<CiBatchUpsertResponse>(await collector.PostAsync(Devices, new { devices }))).Items;

    private Task<ConfigurationItemDto> ItemAsync(Guid? id) => Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{id}");

    /// <summary>A server type of its own, identified by serial number, so tests don't share rules.</summary>
    private async Task<string> ServerTypeAsync()
    {
        var type = $"srv_{Token()}";
        await ReadAsync<object>(await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Server", parentKey = "server" }), HttpStatusCode.Created);
        await ReadAsync<object>(await Manager.PutAsync($"/api/v1/cmdb/identification-rules/{type}", new { rules = BySerial }));
        return type;
    }

    [Fact]
    public async Task Devices_are_created_then_updated_and_keep_what_a_report_leaves_out()
    {
        _postgres.SkipIfUnavailable();
        var collector = await CollectorAsync();
        var created = Assert.Single(await ReportAsync(collector, new
        {
            externalId = "d-1",
            typeKey = "server",
            name = "srv-01",
            serialNumber = $"sn-{Token()}",
            macAddress = "00-15-5d-01-02-0a",
            memoryGb = 64,
            isVirtual = true,
            firmwareVersion = "no field for this on a server",
        }));
        Assert.True(created.Outcome == CiBatchUpsertOutcome.Created, string.Join(" ", created.Errors?.SelectMany(e => e.Value) ?? []));

        var updated = Assert.Single(await ReportAsync(collector, new { externalId = "d-1", typeKey = "server", osVersion = "24.04" }));

        Assert.Equal((CiBatchUpsertOutcome.Updated, created.ItemId), (updated.Outcome, updated.ItemId));
        var item = await ItemAsync(created.ItemId);
        Assert.Equal(("srv-01", CiStatus.Active), (item.Name, item.Status));
        Assert.Equal(("00:15:5D:01:02:0A", 64, true, "24.04"),
            ((string?)item.Ext["mac_address"], (int?)item.Ext["memory_gb"], (bool?)item.Ext["is_virtual"], (string?)item.Ext["os_version"]));
        Assert.False(item.Ext.ContainsKey("firmware_version"));
        Assert.NotNull(item.LastSeenAt);
    }

    /// <summary>A report ignores facts the item's type has no field for, so a mistyped field key would go unnoticed.</summary>
    [Fact]
    public async Task Every_fact_has_a_field_to_go_to()
    {
        _postgres.SkipIfUnavailable();
        var facts = new
        {
            externalId = "full",
            name = "full",
            serialNumber = $"SN-{Token()}",
            manufacturer = "Dell",
            model = "R760",
            hostName = "full.example.com",
            ipAddress = "10.1.2.3",
            macAddress = "00:15:5D:01:02:0B",
            operatingSystem = "Linux",
            osVersion = "6",
            diskGb = 1,
            cpuCores = 2,
            memoryGb = 3,
            isVirtual = false,
            hypervisor = "KVM",
            networkRole = "switch",
            firmwareVersion = "1.2",
        };
        var filled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var typeKey in new[] { "hypervisor_host", "network_device" })
        {
            var device = System.Text.Json.JsonSerializer.SerializeToNode(facts)!.AsObject();
            (device["externalId"], device["typeKey"]) = (typeKey, typeKey);
            var result = Assert.Single(await ReportAsync(await CollectorAsync(), device));
            Assert.Null(result.Errors);
            filled.UnionWith((await ItemAsync(result.ItemId)).Ext.Select(f => f.Key));
        }

        var (sent, errors) = DeviceFacts.Read(new DiscoveredDevice("x", "x", null, facts.serialNumber, facts.manufacturer, facts.model, facts.hostName, facts.ipAddress,
            facts.macAddress, facts.operatingSystem, facts.osVersion, facts.diskGb, facts.cpuCores, facts.memoryGb, facts.isVirtual, facts.hypervisor, facts.networkRole, facts.firmwareVersion));
        Assert.Empty(errors);
        Assert.Equal(15, sent.Count);
        Assert.Subset(filled, sent.Select(f => f.Key).ToHashSet(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_item_made_by_a_person_is_recognized_and_keeps_its_owner_fields()
    {
        _postgres.SkipIfUnavailable();
        var type = await ServerTypeAsync();
        var serial = $"SN-{Token()}";
        var byHand = await ReadAsync<ConfigurationItemDto>(
            await Manager.PostAsync(Items, new { typeKey = type, name = "payroll", ext = new { serial_number = serial, asset_tag = "A-77" } }), HttpStatusCode.Created);

        var result = Assert.Single(await ReportAsync(await CollectorAsync(), new { externalId = "d-1", typeKey = type, name = "srv-02", serialNumber = serial, cpuCores = 8 }));

        Assert.Equal((CiBatchUpsertOutcome.Matched, byHand.Id), (result.Outcome, result.ItemId));
        var item = await ItemAsync(byHand.Id);
        Assert.Equal(("A-77", 8), ((string?)item.Ext["asset_tag"], (int?)item.Ext["cpu_count"]));
    }

    [Fact]
    public async Task Devices_sharing_a_placeholder_serial_number_stay_apart()
    {
        _postgres.SkipIfUnavailable();
        var type = await ServerTypeAsync();
        var results = await ReportAsync(await CollectorAsync(),
            new { externalId = "d-1", typeKey = type, name = "one", serialNumber = "To be filled by O.E.M." },
            new { externalId = "d-2", typeKey = type, name = "two", serialNumber = "To be filled by O.E.M." });
        Assert.All(results, r => Assert.Equal(CiBatchUpsertOutcome.Created, r.Outcome));
        Assert.NotEqual(results[0].ItemId, results[1].ItemId);
    }

    [Fact]
    public async Task An_item_keeps_its_type_when_a_report_says_otherwise()
    {
        _postgres.SkipIfUnavailable();
        var collector = await CollectorAsync();
        var first = Assert.Single(await ReportAsync(collector, new { externalId = "d-1", typeKey = "computer", name = "box" }));
        var second = Assert.Single(await ReportAsync(collector, new { externalId = "d-1", typeKey = "server", osVersion = "11", memoryGb = 32 }));

        Assert.Equal((CiBatchUpsertOutcome.Updated, first.ItemId), (second.Outcome, second.ItemId));
        var item = await ItemAsync(first.ItemId);
        Assert.Equal(("computer", "11"), (item.TypeKey, (string?)item.Ext["os_version"]));
    }

    [Fact]
    public async Task Unusable_devices_fail_alone_and_results_keep_their_order()
    {
        _postgres.SkipIfUnavailable();
        var results = await ReportAsync(await CollectorAsync(),
            new { externalId = "app", typeKey = "application", name = "x" },
            new { externalId = "good", typeKey = "server", name = "good" },
            new { externalId = "abstract", typeKey = "hardware", name = "x" },
            new { externalId = "mac", typeKey = "server", name = "x", macAddress = "nope" },
            new { externalId = "nameless", typeKey = "server" },
            new { typeKey = "server", name = "x" });

        Assert.Equal(["app", "good", "abstract", "mac", "nameless", ""], results.Select(r => r.ExternalId));
        Assert.Equal(CiBatchUpsertOutcome.Created, results[1].Outcome);
        Assert.All(results.Where((_, i) => i != 1), r => Assert.Equal(CiBatchUpsertOutcome.Failed, r.Outcome));
        Assert.Equal(["typeKey"], results[0].Errors!.Keys);
        Assert.Equal(["typeKey"], results[2].Errors!.Keys);
        Assert.Equal(["macAddress"], results[3].Errors!.Keys);
    }

    [Fact]
    public async Task Missing_devices_become_inactive_until_they_are_reported_again()
    {
        _postgres.SkipIfUnavailable();
        var collector = await CollectorAsync();
        var other = await CollectorAsync();
        var id = Assert.Single(await ReportAsync(collector, new { externalId = "d-1", typeKey = "server", name = "srv" })).ItemId;

        var foreign = await ReadAsync<ReportMissingItemsResponse>(await other.PostAsync($"{Devices}/missing", new { externalIds = Ids("d-1"), makeInactive = true }));
        Assert.Equal((0, 1), (foreign.Marked, foreign.Failed.Count));
        Assert.Empty((await other.GetJsonAsync<SyncedItemPage>(Devices)).Items);

        var marked = await ReadAsync<ReportMissingItemsResponse>(await collector.PostAsync($"{Devices}/missing", new { externalIds = Ids("d-1", "never"), makeInactive = true }));
        Assert.Equal((1, "never"), (marked.Marked, Assert.Single(marked.Failed).ExternalId));
        Assert.Equal(CiStatus.Inactive, (await ItemAsync(id)).Status);
        Assert.NotNull(Assert.Single((await collector.GetJsonAsync<SyncedItemPage>(Devices)).Items).MissingSince);

        await ReportAsync(collector, new { externalId = "d-1", typeKey = "server" });
        var back = await ItemAsync(id);
        Assert.Equal((CiStatus.Active, null), (back.Status, back.MissingSince));
    }

    [Fact]
    public async Task The_clients_other_items_are_out_of_reach()
    {
        _postgres.SkipIfUnavailable();
        var both = await RegisterAsync("cmdb.discover", "cmdb.manage");
        var app = await ReadAsync<ConfigurationItemDto>(await both.PutAsync($"{Items}/external/app-1", new { typeKey = "application", name = "Payroll" }), HttpStatusCode.Created);

        Assert.Empty((await both.GetJsonAsync<SyncedItemPage>(Devices)).Items);
        Assert.Equal(CiBatchUpsertOutcome.Failed, Assert.Single(await ReportAsync(both, new { externalId = "app-1", typeKey = "server", name = "taken" })).Outcome);
        var missing = await ReadAsync<ReportMissingItemsResponse>(await both.PostAsync($"{Devices}/missing", new { externalIds = Ids("app-1"), makeInactive = true }));
        Assert.Equal((0, 1), (missing.Marked, missing.Failed.Count));

        var item = await ItemAsync(app.Id);
        Assert.Equal(("Payroll", CiStatus.Active), (item.Name, item.Status));
    }

    [Fact]
    public async Task Cmdb_discover_allows_reporting_devices_and_nothing_else()
    {
        _postgres.SkipIfUnavailable();
        var collector = await CollectorAsync();
        var id = Assert.Single(await ReportAsync(collector, new { externalId = "d-1", typeKey = "server", name = "srv" })).ItemId;

        Assert.Equal(HttpStatusCode.Forbidden, (await collector.GetAsync(Items)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.GetAsync($"{Items}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.GetAsync($"{Items}/external/d-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.PutAsync($"{Items}/external/d-1", new { typeKey = "server", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.PostAsync($"{Items}/external", new { items = new[] { new { externalId = "d-1", item = new { typeKey = "server", name = "x" } } } })).StatusCode);

        var report = new { devices = new[] { new { externalId = "d-1", typeKey = "server", name = "x" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await (await RegisterAsync("cmdb.read", "cmdb.manage")).PostAsync(Devices, report)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.PostAsync(Devices, report)).StatusCode);

        // The System Administrator holds every permission, but isn't an integration.
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PostAsync(Devices, report)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.GetAsync(Devices)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PostAsync($"{Devices}/missing", new { externalIds = Ids("d-1") })).StatusCode);
    }

    [Fact]
    public async Task Reports_that_cannot_be_read_as_a_whole_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var collector = await CollectorAsync();
        var device = new { externalId = "d-1", typeKey = "server", name = "x" };
        Assert.Equal(HttpStatusCode.BadRequest, (await collector.PostAsync(Devices, new { devices = new[] { device, device } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await collector.PostAsync(Devices, new { devices = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await collector.PostAsync(Devices, new { devices = Enumerable.Range(0, 101).Select(i => device with { externalId = $"d-{i}" }) })).StatusCode);
    }
}
