using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Synced items record when their integration last sent them, so ones it stops sending can be found.</summary>
public sealed class CmdbStalenessTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private static readonly DateTimeOffset Start = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(Start);

    public CmdbStalenessTests(PostgresFixture postgres)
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "stale-manager", "itsm-cmdb-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private async Task<ApiClient> RegisterAsync()
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "cmdb.read", "cmdb.manage");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<List<Guid>> StaleAsync(string token, DateTimeOffset before) =>
        [.. (await ReadAsync<ConfigurationItemPage>(await Manager.GetAsync($"{Items}?q={token}&seenBefore={Uri.EscapeDataString(before.ToString("O"))}"))).Items.Select(i => i.Id)];

    [Fact]
    public async Task Items_a_sync_stops_sending_become_stale()
    {
        _postgres.SkipIfUnavailable();
        var token = $"st{Guid.NewGuid():N}"[..12];
        var discovery = await RegisterAsync();
        var keptResponse = await discovery.PutAsync($"{Items}/external/kept-{token}", new { typeKey = "server", name = $"kept {token}" });
        var kept = await ReadAsync<ConfigurationItemDto>(keptResponse);
        var gone = await ReadAsync<ConfigurationItemDto>(await discovery.PutAsync($"{Items}/external/gone-{token}", new { typeKey = "server", name = $"gone {token}" }));
        var manual = await ReadAsync<ConfigurationItemDto>(await Manager.PostAsync(Items, new { typeKey = "server", name = $"manual {token}" }));
        Assert.Equal((Start, Start, (DateTimeOffset?)null), (kept.LastSeenAt!.Value, gone.LastSeenAt!.Value, manual.LastSeenAt));

        // Unchanged resends within the hour record nothing (the ETag stays put); later ones record the sighting only.
        _time.Advance(TimeSpan.FromMinutes(30));
        var resent = await discovery.PutAsync($"{Items}/external/kept-{token}", new { name = $"kept {token}" });
        Assert.Equal(Start, (await ReadAsync<ConfigurationItemDto>(resent)).LastSeenAt);
        Assert.Equal(keptResponse.Headers.ETag, resent.Headers.ETag);
        _time.Advance(TimeSpan.FromDays(10));
        var later = await ReadAsync<ConfigurationItemDto>(await discovery.PutAsync($"{Items}/external/kept-{token}", new { name = $"kept {token}" }));
        Assert.Equal(_time.GetUtcNow(), later.LastSeenAt);
        Assert.Equal(kept.UpdatedAt, later.UpdatedAt);

        // Edits by people don't count as sightings.
        var current = await Manager.GetAsync($"{Items}/{gone.Id}");
        Assert.Equal(HttpStatusCode.OK, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{gone.Id}", new { name = $"gone {token} (edited)" }, current.Headers.ETag!.ToString())).StatusCode);

        Assert.Equal([gone.Id], await StaleAsync(token, _time.GetUtcNow().AddDays(-7)));
        Assert.Equal(2, (await StaleAsync(token, _time.GetUtcNow().AddMinutes(1))).Count);

        // Batches are sightings too.
        await ReadAsync<CiBatchUpsertResponse>(await discovery.PostAsync($"{Items}/external", new { items = new object[] { new { externalId = $"gone-{token}", item = new { name = $"gone {token}" } } } }));
        Assert.Empty(await StaleAsync(token, _time.GetUtcNow().AddDays(-7)));

        // Local times work too.
        Assert.Equal(2, (await StaleAsync(token, _time.GetUtcNow().AddMinutes(1).ToOffset(TimeSpan.FromHours(1)))).Count);
    }
}
