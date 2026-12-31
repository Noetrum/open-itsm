using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Devices;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>What the connectors to clouds and device managers share, against the real API.</summary>
public sealed class InventorySyncTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public InventorySyncTests(PostgresFixture postgres)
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

    [Fact]
    public async Task Devices_come_go_and_return_but_never_all_at_once()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "cmdb.discover");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var issued = await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "sync", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await issued.Content.ReadFromJsonAsync<CreatedKey>(ApiClient.Json, Ct))!.Key;
        var clientOptions = new NoetrumClientOptions { BaseUrl = _factory!.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var api = _factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(clientOptions)]);
        var reporter = new DeviceReporter(NoetrumClientFactory.Create(clientOptions, api), NullLogger<DeviceReporter>.Instance);

        Task<InventorySummary> RunAsync(int[] devices, bool dryRun = false) => new InventorySync(
            new FakeInventory(devices), reporter, Options.Create(new InventoryOptions { DryRun = dryRun }), NullLogger<InventorySync>.Instance).RunAsync(Ct);

        static InventorySummary Summary(int found, int created = 0, int updated = 0, int missing = 0, bool refused = false) =>
            new(found, new ReportCounts(created, 0, updated, 0), missing, refused);

        int[] all = [.. Enumerable.Range(0, 8)];
        Assert.Equal(Summary(8), await RunAsync(all, dryRun: true));
        Assert.Equal(Summary(8, created: 8), await RunAsync(all));
        Assert.Equal(Summary(5, updated: 5, missing: 3), await RunAsync(all[3..]));
        Assert.Equal(Summary(8, updated: 8), await RunAsync(all));

        // Six of eight is more than chance, and none at all says that access was lost.
        Assert.Equal(Summary(2, updated: 2, refused: true), await RunAsync(all[..2]));
        Assert.Equal(Summary(0, refused: true), await RunAsync([]));
        Assert.All(await reporter.GetKnownAsync(Ct), k => Assert.Null(k.MissingSince));
    }

    private sealed class FakeInventory(int[] devices) : IInventory
    {
        public Task<Inventory> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Inventory.Of([.. devices.Select(d => new DiscoveredDevice { ExternalId = $"vm:{d}", TypeKey = "server", Name = $"vm{d}" })]));
    }
}
