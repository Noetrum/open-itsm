using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Caps on relationships and work item links, set low here, so one item can't grow lists every reader loads.</summary>
public sealed class CmdbLimitsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbLimitsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Cmdb:MaxRelationshipsPerItem", "2")
            .WithSetting("Cmdb:MaxLinksPerWorkItem", "2");
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "limits-manager", "itsm-cmdb-managers");

    private ApiClient DeskManager => new(_http!, "limits-desk", "itsm-desk-managers");

    private async Task<Guid> CreateAsync(string name)
    {
        var response = await Manager.PostAsync(Items, new { typeKey = "server", name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id;
    }

    private Task<HttpResponseMessage> RelateAsync(Guid source, Guid target) =>
        Manager.PostAsync($"{Items}/{source}/relationships", new { kind = "DependsOn", targetId = target });

    [Fact]
    public async Task Items_have_a_capped_number_of_relationships_in_both_directions()
    {
        _postgres.SkipIfUnavailable();
        var (hub, a, b, c) = (await CreateAsync("hub"), await CreateAsync("a"), await CreateAsync("b"), await CreateAsync("c"));
        Assert.Equal(HttpStatusCode.Created, (await RelateAsync(hub, a)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RelateAsync(b, hub)).StatusCode);

        // The hub is full whichever side it's on; c isn't, but the relationship would touch the hub.
        Assert.Equal(HttpStatusCode.Conflict, (await RelateAsync(hub, c)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await RelateAsync(c, hub)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RelateAsync(c, a)).StatusCode);
        Assert.Equal(2, (await Manager.GetJsonAsync<List<RelationshipDto>>($"{Items}/{hub}/relationships")).Count);
    }

    [Fact]
    public async Task Work_items_link_a_capped_number_of_items()
    {
        _postgres.SkipIfUnavailable();
        var created = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Outage", priority = 2 });
        var workItem = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id;
        var links = $"/api/v1/work-items/{workItem}/configuration-items";
        var (a, b, c) = (await CreateAsync("la"), await CreateAsync("lb"), await CreateAsync("lc"));

        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{a}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{b}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await DeskManager.PutAsync($"{links}/{c}")).StatusCode);

        // Relinking an item already there is still fine.
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{a}")).StatusCode);
        Assert.Equal(2, (await DeskManager.GetJsonAsync<List<ConfigurationItemSummaryDto>>(links)).Count);
    }
}
