using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>What's installed on devices: reporting it, and looking it up by device and by program.</summary>
public sealed class InstalledSoftwareTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Devices = "/api/v1/discovery/devices";
    private const string Software = "/api/v1/cmdb/software";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public InstalledSoftwareTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = postgres.Host;
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "soft-manager", "itsm-cmdb-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private static object App(string name, string? version = null, string? publisher = null) => new { name, version, publisher };

    private async Task<ApiClient> CollectorAsync(string permission = "cmdb.discover")
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permission);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task<Guid> DeviceAsync(ApiClient collector, string externalId)
    {
        object[] devices = [new { externalId, typeKey = "server", name = externalId }];
        return Assert.Single((await ReadAsync<CiBatchUpsertResponse>(await collector.PostAsync(Devices, new { devices }))).Items).ItemId!.Value;
    }

    private static Task<HttpResponseMessage> SendAsync(ApiClient collector, string externalId, params object[] software) =>
        collector.PostAsync($"{Devices}/software", new { externalId, software });

    private static async Task<(int Installed, int Added, int Removed)> ReportAsync(ApiClient collector, string externalId, params object[] software)
    {
        var response = await ReadAsync<ReportSoftwareResponse>(await SendAsync(collector, externalId, software));
        return (response.Installed, response.Added, response.Removed);
    }

    private Task<ItemSoftwareDto> OnAsync(Guid itemId) => Manager.GetJsonAsync<ItemSoftwareDto>($"/api/v1/cmdb/items/{itemId}/software");

    [Fact]
    public async Task A_report_replaces_the_list_and_remembers_since_when()
    {
        _postgres.SkipIfUnavailable();
        var (collector, t) = (await CollectorAsync(), Token());
        var id = await DeviceAsync(collector, "s1");
        Assert.Equal((null, 0), ((await OnAsync(id)).ReportedAt, (await OnAsync(id)).Items.Count));

        Assert.Equal((4, 4, 0), await ReportAsync(collector, "s1",
            App($"zlib {t}", "1.3"), App($"Kernel {t}", "6.8", "Ubuntu"), App($"Kernel {t}", "6.11", "Ubuntu"),
            App($" zlib {t}\u0007", "1.3 "), App($"nameless version {t}"), App("  ", "1")));
        var first = await OnAsync(id);
        Assert.Equal([$"Kernel {t}", $"Kernel {t}", $"nameless version {t}", $"zlib {t}"], first.Items.Select(i => i.Name));
        Assert.Equal((null, null), (first.Items[2].Version, first.Items[2].Publisher));

        Assert.Equal((2, 1, 3), await ReportAsync(collector, "s1", App($"zlib {t}", "1.3"), App($"Kernel {t}", "6.12", "Ubuntu")));
        var second = await OnAsync(id);
        Assert.NotEqual(first.ReportedAt, second.ReportedAt);
        Assert.Equal(first.Items[3], second.Items[1]);

        Assert.Equal((0, 0, 2), await ReportAsync(collector, "s1"));
        Assert.NotNull((await OnAsync(id)).ReportedAt);
    }

    [Fact]
    public async Task Programs_can_be_found_with_the_devices_that_have_them()
    {
        _postgres.SkipIfUnavailable();
        var (collector, t) = (await CollectorAsync(), Token());
        Guid[] ids = [await DeviceAsync(collector, $"a{t}"), await DeviceAsync(collector, $"b{t}"), await DeviceAsync(collector, $"c{t}")];
        await ReportAsync(collector, $"a{t}", App($"App_{t}", "1", "Acme"), App($"App_{t}", "2", "Acme"), App($"other {t}"));
        await ReportAsync(collector, $"b{t}", App($"App_{t}", "1", "Acme"));
        await ReportAsync(collector, $"c{t}", App($"app {t}", "9"), App($"App_{t}", "1", "Acme"));

        var page = await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q={t}&limit=2");
        Assert.Equal([($"app {t}", 1), ($"App_{t}", 3)], page.Items.Select(i => (i.Name, i.Devices)));
        Assert.Equal($"other {t}", Assert.Single((await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q={t}&limit=2&after={page.Next}")).Items).Name);

        // An underscore is one, not any character.
        var app = Assert.Single((await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q=app_{t}")).Items);
        var detail = await Manager.GetJsonAsync<SoftwareDetail>($"{Software}/{app.Id}");
        Assert.Equal(("Acme", 3), (detail.Publisher, detail.Devices));
        Assert.Equal([("1", 3), ("2", 1)], detail.Versions.Select(v => (v.Version!, v.Devices)));

        var devices = await Manager.GetJsonAsync<SoftwareDevicePage>($"{Software}/{app.Id}/items?limit=2");
        var rest = await Manager.GetJsonAsync<SoftwareDevicePage>($"{Software}/{app.Id}/items?limit=2&after={devices.Next}");
        Assert.Equal(ids.Order(), devices.Items.Concat(rest.Items).Select(d => d.ItemId).Order());
        Assert.Null(rest.Next);
        Assert.Equal(ids[0], Assert.Single((await Manager.GetJsonAsync<SoftwareDevicePage>($"{Software}/{app.Id}/items?version=2")).Items).ItemId);

        // Gone from every device, it's no longer listed.
        await ReportAsync(collector, $"a{t}", App($"App_{t}", "1", "Acme"));
        Assert.Empty((await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q=other {t}")).Items);
    }

    [Fact]
    public async Task Only_the_integration_that_reports_a_device_can_report_its_software()
    {
        _postgres.SkipIfUnavailable();
        var (collector, other) = (await CollectorAsync(), await CollectorAsync());
        var id = await DeviceAsync(collector, "mine");

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(other, "mine", App("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(collector, "never-reported", App("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(Root, "mine", App("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(await CollectorAsync("cmdb.read"), "mine", App("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await collector.PostAsync($"{Devices}/software", new { externalId = "mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(collector, "mine", [.. Enumerable.Range(0, 10_001).Select(i => App($"p{i}"))])).StatusCode);
        Assert.Null((await OnAsync(id)).ReportedAt);

        // Reporting it doesn't let the collector read it.
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.GetAsync($"/api/v1/cmdb/items/{id}/software")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await collector.GetAsync(Software)).StatusCode);
    }

    [Fact]
    public async Task Devices_reporting_the_same_new_programs_at_once_share_them()
    {
        _postgres.SkipIfUnavailable();
        var (collector, t) = (await CollectorAsync(), Token());
        string[] devices = [.. Enumerable.Range(0, 6).Select(i => $"d{i}-{t}")];
        foreach (var device in devices)
        {
            await DeviceAsync(collector, device);
        }

        object[] software = [.. Enumerable.Range(0, 300).Select(i => App($"lib{i:000}-{t}", "1", "Debian"))];
        await Task.WhenAll(devices.Append(devices[0]).Select(d => ReportAsync(collector, d, Random.Shared.GetItems(software, 600))));
        await Task.WhenAll(devices.Select(d => ReportAsync(collector, d, software)));

        var page = await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q=-{t}&limit=200");
        Assert.Equal(200, page.Items.Count);
        Assert.All(page.Items, i => Assert.Equal(6, i.Devices));
    }

    [Fact]
    public async Task Names_that_only_look_the_same_are_different_programs()
    {
        _postgres.SkipIfUnavailable();
        var (collector, t) = (await CollectorAsync(), Token());
        var id = await DeviceAsync(collector, $"look{t}");
        object[] software = [App($"soft{t}"), App($"so\u00ADft{t}"), App($"Soft{t}"), App($"s\u00F6ft{t}"), App($"[so]ft{t}")];

        Assert.Equal((5, 5, 0), await ReportAsync(collector, $"look{t}", software));
        Assert.Equal((5, 0, 0), await ReportAsync(collector, $"look{t}", software));
        Assert.Equal(5, (await OnAsync(id)).Items.Count);

        // Pages neither repeat nor skip names that sort alike.
        var (names, after) = (new List<string>(), "");
        do
        {
            var page = await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q={t}&limit=1{after}");
            names.AddRange(page.Items.Select(i => i.Name));
            after = page.Next is { } next ? $"&after={next}" : null;
        }
        while (after is not null && names.Count < 10);
        Assert.Equal((5, 5), (names.Count, names.Distinct(StringComparer.Ordinal).Count()));

        // A bracket is one, not a set of characters.
        Assert.Equal($"[so]ft{t}", Assert.Single((await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q=[SO]ft{t}")).Items).Name);
    }

    [Fact]
    public async Task Devices_that_report_the_same_thousands_of_new_programs_at_once_all_succeed()
    {
        _postgres.SkipIfUnavailable();
        var (collector, t) = (await CollectorAsync(), Token());
        string[] devices = [$"x{t}", $"y{t}", $"z{t}"];
        foreach (var device in devices)
        {
            await DeviceAsync(collector, device);
        }

        // More than the 2,100 parameters SQL Server takes.
        object[] software = [.. Enumerable.Range(0, 2_500).Select(i => App($"bulk {i} {t}", "1", "Acme"))];
        var reports = await Task.WhenAll(devices.Select((d, i) => ReportAsync(collector, d, i % 2 == 0 ? software : [.. software.Reverse()])));
        Assert.All(reports, r => Assert.Equal((2_500, 2_500, 0), r));
        Assert.Equal(3, Assert.Single((await Manager.GetJsonAsync<SoftwarePage>($"{Software}?q=bulk 7 {t}")).Items).Devices);
    }
}
