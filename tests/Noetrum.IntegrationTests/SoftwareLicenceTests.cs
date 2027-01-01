using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Licences compared with the devices that have the software.</summary>
public sealed class SoftwareLicenceTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Licences = "/api/v1/cmdb/licences";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public SoftwareLicenceTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "licence-manager", "itsm-cmdb-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    /// <summary>Devices with the software named for each.</summary>
    private async Task<List<Guid>> DevicesAsync(params string[][] software)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "cmdb.discover");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var collector = new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
        var ids = new List<Guid>();
        foreach (var (names, i) in software.Select((s, i) => (s, i)))
        {
            object[] devices = [new { externalId = $"d{i}", typeKey = "server", name = $"d{i}" }];
            ids.Add(Assert.Single((await ReadAsync<CiBatchUpsertResponse>(await collector.PostAsync("/api/v1/discovery/devices", new { devices }))).Items).ItemId!.Value);
            await ReadAsync<ReportSoftwareResponse>(await collector.PostAsync("/api/v1/discovery/devices/software", new { externalId = $"d{i}", software = names.Select(name => new { name, version = "1" }) }));
        }

        return ids;
    }

    private async Task<Guid> TitleAsync(string name) =>
        Assert.Single((await Manager.GetJsonAsync<SoftwarePage>($"/api/v1/cmdb/software?q={name}")).Items).Id;

    [Fact]
    public async Task Devices_count_once_against_the_purchases_valid_today()
    {
        _postgres.SkipIfUnavailable();
        var (draw, plan) = ($"draw{Token()}", $"plan{Token()}");
        var devices = await DevicesAsync([draw, plan], [draw], [plan]);
        Guid[] products = [await TitleAsync(draw), await TitleAsync(plan)];
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        object[] purchases =
        [
            new { quantity = 2, expiresOn = today.AddDays(30), reference = " PO-1 " },
            new { quantity = 50, expiresOn = today.AddDays(-2) },
            new { quantity = 50, startsOn = today.AddDays(2) },
        ];

        var created = await ReadAsync<LicenceDto>(await Manager.PostAsync(Licences, new { name = $"Suite {draw}", products, purchases }));

        Assert.Equal((2L, 3, 1L), (created.Owned, created.Used, created.Shortfall));
        Assert.Equal((today.AddDays(30), "PO-1"), (created.ExpiresOn, created.Purchases[0].Reference));
        Assert.Equal([2, 2], created.Products.Select(p => p.Devices));

        // Retiring a device frees its licence.
        var item = await Manager.GetAsync($"/api/v1/cmdb/items/{devices[1]}");
        var read = (await item.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!;
        await ReadAsync<ConfigurationItemDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/cmdb/items/{devices[1]}", new { read.TypeKey, read.Name, status = "Retired" }, item.Headers.ETag!.Tag));
        var listed = Assert.Single(await Manager.GetJsonAsync<List<LicenceSummary>>(Licences), l => l.Id == created.Id);
        Assert.Equal((2L, 2, 0L, 2), (listed.Owned, listed.Used, listed.Shortfall, listed.Products));
    }

    [Fact]
    public async Task A_program_is_covered_once_and_a_site_licence_has_no_limit()
    {
        _postgres.SkipIfUnavailable();
        var name = $"edit{Token()}";
        await DevicesAsync([name]);
        Guid[] products = [await TitleAsync(name)];
        object[] purchases = [new { quantity = (int?)null }];
        var first = await ReadAsync<LicenceDto>(await Manager.PostAsync(Licences, new { name, products, purchases }));
        Assert.Equal((null, 1, 0L), (first.Owned, first.Used, first.Shortfall));

        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Licences, new { name = "Second", products })).StatusCode);

        // Freed by an update, then by deleting.
        var emptied = await ReadAsync<LicenceDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Licences}/{first.Id}", new { name }, first.Version));
        Assert.Empty(emptied.Products);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Licences}/{first.Id}", new { name }, first.Version)).StatusCode);
        var second = await ReadAsync<LicenceDto>(await Manager.PostAsync(Licences, new { name = "Second", products }));
        Assert.Equal((0L, 1L), (second.Owned, second.Shortfall));
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Licences}/{second.Id}", null, second.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync($"{Licences}/{second.Id}")).StatusCode);
        await ReadAsync<LicenceDto>(await Manager.PostAsync(Licences, new { name = "Third", products }));
    }

    [Fact]
    public async Task Mistakes_are_named_by_field()
    {
        _postgres.SkipIfUnavailable();
        object[] purchases = [new { quantity = 0 }, new { quantity = 1, startsOn = "2027-02-01", expiresOn = "2027-01-01" }];
        var response = await Manager.PostAsync(Licences, new { name = " ", products = new[] { Guid.NewGuid() }, purchases });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.All(["\"name\"", "\"products\"", "purchases[0].quantity", "purchases[1].expiresOn"], field => Assert.Contains(field, body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reading_and_changing_are_separate_permissions()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.OK, (await new ApiClient(_http!, "licence-desk", "itsm-desk-managers").GetAsync(Licences)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "licence-desk", "itsm-desk-managers").PostAsync(Licences, new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "licence-agent", "itsm-agents").GetAsync(Licences)).StatusCode);
    }
}
