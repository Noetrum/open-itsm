using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Counting the work item list by a field, against real Postgres.</summary>
public sealed class WorkItemGroupsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemGroupsTests(PostgresFixture postgres)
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

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static string Marked(string marker) => $$"""{"contains":[{"var":"description"},"{{marker}}"]}""";

    private static async Task<WorkItemGroups> GroupsAsync(ApiClient client, string by, string filter)
    {
        var response = await client.GetAsync($"{WorkItems}/groups?by={by}&filter={Uri.EscapeDataString(filter)}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{by}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<WorkItemGroups>(ApiClient.Json, Ct))!;
    }

    private async Task<string> CreateItemsAsync()
    {
        var marker = $"group-{Guid.NewGuid():N}";
        foreach (var (priority, typeKey) in new[] { (3, "incident"), (1, "problem"), (3, "incident"), (2, "change") })
        {
            var response = await DeskManager.PostAsync(WorkItems, new { typeKey, title = "Grouped", description = marker, priority });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        }

        return marker;
    }

    [Fact]
    public async Task Each_groups_filter_lists_exactly_the_items_it_counted()
    {
        _postgres.SkipIfUnavailable();
        var filter = Marked(await CreateItemsAsync());
        var first = (await (await DeskManager.GetAsync($"{WorkItems}?filter={Uri.EscapeDataString(filter)}")).Content.ReadFromJsonAsync<WorkItemPage>(ApiClient.Json, Ct))!.Items[^1];
        var read = await DeskManager.GetAsync($"{WorkItems}/{first.Id}");
        var moved = await DeskManager.PatchAsync($"{WorkItems}/{first.Id}", """{"status":"in_progress"}""", read.Headers.ETag!.ToString());
        Assert.True(moved.StatusCode == HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));

        foreach (var by in WorkItemService.GroupFields)
        {
            var groups = await GroupsAsync(DeskManager, by, filter);
            Assert.Equal(4, groups.Total);
            Assert.Equal(groups.GroupCount, groups.Groups.Count);
            Assert.Equal(4, groups.Groups.Sum(g => g.Count));
            foreach (var group in groups.Groups)
            {
                var combined = Uri.EscapeDataString($$"""{"and":[{{filter}},{{group.Filter}}]}""");
                var page = (await (await DeskManager.GetAsync($"{WorkItems}?filter={combined}")).Content.ReadFromJsonAsync<WorkItemPage>(ApiClient.Json, Ct))!;
                Assert.True(page.Items.Count == group.Count, $"{by} {group.Label}: {page.Items.Count} listed, {group.Count} counted");
            }
        }

        Assert.Equal([("P1", 1), ("P2", 1), ("P3", 2)], (await GroupsAsync(DeskManager, "priority", filter)).Groups.Select(g => (g.Label, g.Count)));
        Assert.Equal(["Change", "Incident", "Problem"], (await GroupsAsync(DeskManager, "typeKey", filter)).Groups.Select(g => g.Label));
        Assert.Equal(["New", "In progress"], (await GroupsAsync(DeskManager, "status", filter)).Groups.Select(g => g.Label));
        var unassigned = Assert.Single((await GroupsAsync(DeskManager, "assigneeId", filter)).Groups);
        Assert.Null(unassigned.Value);
        Assert.Equal("Unassigned", unassigned.Label);
    }

    [Fact]
    public async Task Counts_leave_out_items_the_caller_cannot_read()
    {
        _postgres.SkipIfUnavailable();
        var marker = await CreateItemsAsync();
        var requester = new ApiClient(_http!, "group-requester");
        var own = await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Mine", description = marker, priority = 4 });
        Assert.True(own.StatusCode == HttpStatusCode.Created, await own.Content.ReadAsStringAsync(Ct));

        Assert.Equal(5, (await GroupsAsync(DeskManager, "priority", Marked(marker))).Total);
        var seen = await GroupsAsync(requester, "priority", Marked(marker));
        Assert.Equal(1, seen.Total);
        Assert.Equal("P4", Assert.Single(seen.Groups).Label);
    }

    [Fact]
    public async Task Other_fields_and_bad_filters_are_refused()
    {
        _postgres.SkipIfUnavailable();
        foreach (var (query, field) in new[] { ("", "by"), ("?by=title", "by"), ("?by=ext.site", "by"), ("?by=status&filter=nonsense", "filter") })
        {
            var response = await DeskManager.GetAsync($"{WorkItems}/groups{query}");
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{query}: {response.StatusCode}");
            Assert.True((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!.AsObject().ContainsKey(field), query);
        }
    }
}
