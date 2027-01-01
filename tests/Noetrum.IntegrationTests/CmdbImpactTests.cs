using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>What an outage or change of configuration items affects, and what they need.</summary>
public sealed class CmdbImpactTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public CmdbImpactTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "impact-manager", "itsm-cmdb-managers");

    private ApiClient Desk => new(_http!, "impact-desk", "itsm-desk-managers");

    private async Task<Guid> CreateAsync(string name, string status = "Active")
    {
        var response = await Manager.PostAsync(Items, new { typeKey = "server", name, status });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id;
    }

    private async Task RelateAsync(Guid source, string kind, Guid target) =>
        Assert.Equal(HttpStatusCode.Created, (await Manager.PostAsync($"{Items}/{source}/relationships", new { kind, targetId = target })).StatusCode);

    private static string[] Steps(ImpactDto map) => [.. map.Items.Select(i => $"{i.Step} {i.Name}").Order(StringComparer.Ordinal)];

    [Fact]
    public async Task The_map_follows_what_needs_an_item_step_by_step()
    {
        _postgres.SkipIfUnavailable();
        var (rack, server, app, service, network) = (await CreateAsync("rack"), await CreateAsync("server"), await CreateAsync("app"), await CreateAsync("service"), await CreateAsync("switch"));
        await RelateAsync(rack, "Contains", server);
        await RelateAsync(app, "RunsOn", server);
        await RelateAsync(service, "DependsOn", app);
        await RelateAsync(service, "Uses", server);
        await RelateAsync(server, "ConnectedTo", network);

        var affected = await Manager.GetJsonAsync<ImpactDto>($"{Items}/{rack}/impact");
        Assert.Equal(["0 rack", "1 server", "2 app", "2 service"], Steps(affected));
        Assert.Equal(4, affected.Links.Count);
        Assert.False(affected.IsTruncated);

        // The server failing leaves its rack standing, and nothing follows a mere connection.
        Assert.Equal(["0 server", "1 app", "1 service"], Steps(await Manager.GetJsonAsync<ImpactDto>($"{Items}/{server}/impact?direction=Affects")));
        Assert.Equal(["0 service", "1 app", "1 server", "2 rack"], Steps(await Manager.GetJsonAsync<ImpactDto>($"{Items}/{service}/impact?direction=Needs")));
    }

    [Fact]
    public async Task Circles_end_and_retired_items_are_left_out()
    {
        _postgres.SkipIfUnavailable();
        var (a, b, c, d) = (await CreateAsync("a"), await CreateAsync("b"), await CreateAsync("c"), await CreateAsync("d"));
        await RelateAsync(a, "DependsOn", b);
        await RelateAsync(b, "DependsOn", a);
        await RelateAsync(c, "DependsOn", a);
        await RelateAsync(d, "DependsOn", c);
        var retired = await Manager.GetAsync($"{Items}/{c}");
        var item = (await retired.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!;
        var request = new { item.TypeKey, item.Name, status = "Retired" };
        Assert.Equal(HttpStatusCode.OK, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{c}", request, retired.Headers.ETag!.Tag)).StatusCode);

        var map = await Manager.GetJsonAsync<ImpactDto>($"{Items}/{a}/impact");

        Assert.Equal(["0 a", "1 b"], Steps(map));
        Assert.Equal(2, map.Links.Count);
    }

    [Fact]
    public async Task The_map_stops_after_its_last_step_and_says_so()
    {
        _postgres.SkipIfUnavailable();
        var first = await CreateAsync("chain 0");
        var last = first;
        for (var i = 1; i <= CiImpactService.MaxSteps + 1; i++)
        {
            var next = await CreateAsync($"chain {i}");
            await RelateAsync(next, "DependsOn", last);
            last = next;
        }

        var map = await Manager.GetJsonAsync<ImpactDto>($"{Items}/{first}/impact");

        Assert.Equal(CiImpactService.MaxSteps, map.Items.Max(i => i.Step));
        Assert.True(map.IsTruncated);
    }

    [Fact]
    public async Task A_ticket_starts_from_its_items_for_people_who_can_read_it()
    {
        _postgres.SkipIfUnavailable();
        var (one, two, app) = (await CreateAsync("one"), await CreateAsync("two"), await CreateAsync("needs both"));
        await RelateAsync(app, "RunsOn", one);
        await RelateAsync(app, "RunsOn", two);
        var created = await Desk.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Impact", priority = 3 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ticket = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id;
        foreach (var id in new[] { one, two })
        {
            Assert.Equal(HttpStatusCode.OK, (await Desk.PutAsync($"/api/v1/work-items/{ticket}/configuration-items/{id}", new { })).StatusCode);
        }

        var url = $"/api/v1/work-items/{ticket}/configuration-items/impact";
        Assert.Equal(["0 one", "0 two", "1 needs both"], Steps(await Desk.GetJsonAsync<ImpactDto>(url)));

        // A CMDB Manager can read items but not tickets.
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Unknown_items_and_directions_are_refused()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync($"{Items}/{Guid.NewGuid()}/impact")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.GetAsync($"{Items}/{await CreateAsync("x")}/impact?direction=7")).StatusCode);
    }
}
