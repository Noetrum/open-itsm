using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Client;
using Noetrum.Connectors.Collector;
using Noetrum.Connectors.Devices;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>The on-prem collector against the real API, with a stand-in for the network.</summary>
public sealed class CollectorTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly string _directory = Directory.CreateTempSubdirectory("collector-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly FakeNetwork _network = new();

    public CollectorTests(PostgresFixture postgres)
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
        Directory.Delete(_directory, recursive: true);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "col-manager", "itsm-cmdb-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Scans_are_reported_with_only_the_discovery_permission()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "cmdb.discover");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var issued = await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "collector", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await ReadAsync<CreatedKey>(issued)).Key;
        var clientOptions = new NoetrumClientOptions { BaseUrl = _factory!.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var api = _factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(clientOptions)]);

        CollectorSync Collector(bool dryRun = false)
        {
            var scan = Options.Create(new ScanOptions { Targets = { "10.0.0.0/28" }, Exclude = { "10.0.0.9" }, StatePath = _directory, DryRun = dryRun });
            return new CollectorSync(
                new NetworkScanner([_network], scan, NullLogger<NetworkScanner>.Instance), new DeviceReporter(NoetrumClientFactory.Create(clientOptions, api), NullLogger<DeviceReporter>.Instance), new DeviceIdStore(scan),
                scan, Options.Create(new TypeOptions()), _time, NullLogger<CollectorSync>.Instance);
        }

        _network.Devices["10.0.0.2"] = new Finding { Kind = DeviceKind.NetworkDevice, SerialNumber = "FOC1234ABCD", HostName = "sw1.example.com", Manufacturer = "Cisco", NetworkRole = "switch", FirmwareVersion = "17.9" };
        _network.Devices["10.0.0.3"] = new Finding { Kind = DeviceKind.Server, SerialNumber = "SRV1234", MacAddress = "b0:7b:25:00:00:01", HostName = "db1", OperatingSystem = "Ubuntu", OsVersion = "24.04", MemoryGb = 128, IsVirtual = false };
        _network.Devices["10.0.0.9"] = new Finding { Kind = DeviceKind.Server, SerialNumber = "EXCLUDED1", HostName = "leave-me-alone" };
        _network.Broken.Add("10.0.0.4");

        Assert.Equal(new ScanSummary(2, 0, 0, 0, 0, 0, false), await Collector(dryRun: true).RunAsync(Ct));
        Assert.Equal(new ScanSummary(2, 2, 0, 0, 0, 0, false), await Collector().RunAsync(Ct));
        Assert.DoesNotContain("10.0.0.9", _network.Asked);

        // Tomorrow the serial number can't be read, and the address is another one.
        _network.Devices.Remove("10.0.0.3");
        _network.Devices["10.0.0.5"] = new Finding { Kind = DeviceKind.Server, MacAddress = "B0:7B:25:00:00:01", HostName = "db1", OsVersion = "26.04", OperatingSystem = "Ubuntu", Software = [new SoftwareEntry("nginx", "1.24", "Ubuntu")] };
        Assert.Equal((2, 0, 0), await RunAsync());

        var items = (await Manager.GetJsonAsync<CiPage>("/api/v1/cmdb/items?limit=50")).Items.ToDictionary(i => i.Name);
        Assert.Equal(["db1", "sw1"], items.Keys.Order());
        var server = await Manager.GetJsonAsync<ConfigurationItemDto>($"/api/v1/cmdb/items/{items["db1"].Id}");
        Assert.Equal(("server", "SRV1234", "10.0.0.5", "26.04"), (server.TypeKey, Ext(server, "serial_number"), Ext(server, "ip_address"), Ext(server, "os_version")));
        Assert.Equal("nginx", Assert.Single((await Manager.GetJsonAsync<ItemSoftwareDto>($"/api/v1/cmdb/items/{server.Id}/software")).Items).Name);
        Assert.Equal("switch", Ext(await Manager.GetJsonAsync<ConfigurationItemDto>($"/api/v1/cmdb/items/{items["sw1"].Id}"), "network_role"));

        // Unseen for a while is not gone; for a month is, but not when the whole network is silent.
        _network.Devices.Remove("10.0.0.5");
        _time.Advance(TimeSpan.FromDays(20));
        Assert.Equal((1, 0, 0), await RunAsync());
        _time.Advance(TimeSpan.FromDays(20));
        var silent = new Dictionary<string, Finding>(_network.Devices);
        _network.Devices.Clear();
        Assert.Equal(new ScanSummary(0, 0, 0, 0, 0, 0, true), await Collector().RunAsync(Ct));
        _network.Devices["10.0.0.2"] = silent["10.0.0.2"];
        Assert.Equal((1, 0, 1), await RunAsync());
        Assert.Equal(CiStatus.Inactive, (await Manager.GetJsonAsync<ConfigurationItemDto>($"/api/v1/cmdb/items/{server.Id}")).Status);
        Assert.Equal((1, 0, 0), await RunAsync());

        async Task<(int Found, int Created, int Missing)> RunAsync()
        {
            var summary = await Collector().RunAsync(Ct);
            Assert.Equal((0, false), (summary.Failed, summary.MissingRefused));
            return (summary.Found, summary.Created, summary.Missing);
        }
    }

    private static string? Ext(ConfigurationItemDto item, string field) => item.Ext?[field]?.ToString();

    private sealed record CiPage(IReadOnlyList<CiRow> Items);

    private sealed record CiRow(Guid Id, string Name);

    private sealed class FakeNetwork : IDeviceProbe
    {
        public Dictionary<string, Finding> Devices { get; } = [];

        public HashSet<string> Broken { get; } = [];

        public System.Collections.Concurrent.ConcurrentBag<string> Asked { get; } = [];

        public int Rank => 1;

        public Task<Finding?> ReadAsync(IPAddress address, CancellationToken cancellationToken)
        {
            Asked.Add(address.ToString());
            return Broken.Contains(address.ToString()) ? throw new InvalidDataException("Gibberish") : Task.FromResult(Devices.GetValueOrDefault(address.ToString()));
        }
    }
}
