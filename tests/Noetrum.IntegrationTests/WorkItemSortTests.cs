using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Sorting the work item list and paging through it, against real Postgres and its collation.</summary>
public sealed class WorkItemSortTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemSortTests(PostgresFixture postgres)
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

    private static string Marked(string marker) => Uri.EscapeDataString($$"""{"contains":[{"var":"description"},"{{marker}}"]}""");

    /// <summary>Seven items with repeated priorities and titles, so every order has ties to break.</summary>
    private async Task<string> CreateItemsAsync()
    {
        var marker = $"sort-{Guid.NewGuid():N}";
        (string Title, int Priority, string Type)[] items =
            [("beta", 3, "incident"), ("Alpha", 1, "problem"), ("beta", 3, "incident"), ("ärger", 2, "change"), ("Zulu's \"x\"", 1, "incident"), ("alpha", 3, "problem"), ("_low", 5, "incident")];
        foreach (var (title, priority, typeKey) in items)
        {
            var response = await DeskManager.PostAsync(WorkItems, new { typeKey, title, description = marker, priority });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        }

        return marker;
    }

    private async Task<WorkItemPage> PageAsync(string query)
    {
        var response = await DeskManager.GetAsync($"{WorkItems}?{query}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{query}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<WorkItemPage>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Every_order_pages_through_each_item_once()
    {
        _postgres.SkipIfUnavailable();
        var marker = await CreateItemsAsync();
        foreach (var field in WorkItemSortFields)
        {
            foreach (var sort in new[] { field, $"-{field}" })
            {
                var query = $"filter={Marked(marker)}&sort={sort}";
                var whole = await PageAsync(query);
                Assert.Equal(7, whole.Items.Count);
                Assert.Null(whole.NextCursor);

                var paged = new List<Guid>();
                string? cursor = null;
                do
                {
                    var page = await PageAsync($"{query}&limit=2{(cursor is null ? "" : $"&cursor={cursor}")}");
                    paged.AddRange(page.Items.Select(i => i.Id));
                    cursor = page.NextCursor;
                }
                while (cursor is not null && paged.Count < 20);

                Assert.Equal(whole.Items.Select(i => i.Id), paged);
            }
        }

        var urgentFirst = await PageAsync($"filter={Marked(marker)}&sort=priority");
        Assert.Equal([1, 1, 2, 3, 3, 3, 5], urgentFirst.Items.Select(i => i.Priority));

        // Equal values are newest first.
        Assert.Equal(["Zulu's \"x\"", "Alpha"], urgentFirst.Items.Take(2).Select(i => i.Title));
    }

    private static readonly string[] WorkItemSortFields = ["createdAt", "number", "priority", "title", "typeKey", "updatedAt"];

    [Fact]
    public async Task A_page_starts_where_the_last_one_ended_even_if_that_item_changed()
    {
        _postgres.SkipIfUnavailable();
        var marker = await CreateItemsAsync();
        var query = $"filter={Marked(marker)}&sort=priority";
        var first = await PageAsync($"{query}&limit=3");
        var last = first.Items[^1];

        var read = await DeskManager.GetAsync($"{WorkItems}/{last.Id}");
        var patched = await DeskManager.PatchAsync($"{WorkItems}/{last.Id}", """{"priority":1}""", read.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        var rest = await PageAsync($"{query}&limit=10&cursor={first.NextCursor}");
        Assert.Equal(4, rest.Items.Count);
        Assert.Empty(rest.Items.Select(i => i.Id).Intersect(first.Items.Select(i => i.Id)));
    }

    [Fact]
    public async Task Bad_sorts_and_cursors_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var marker = await CreateItemsAsync();
        var filter = $"filter={Marked(marker)}";
        var byTitle = (await PageAsync($"{filter}&sort=title&limit=2")).NextCursor;
        var newest = await PageAsync($"{filter}&limit=2");
        Assert.NotNull(newest.NextBefore);
        Assert.Null((await PageAsync($"{filter}&sort=title&limit=2")).NextBefore);

        foreach (var (query, field) in new[]
        {
            ("sort=description", "sort"),
            ("sort=-", "sort"),
            ("sort=title&cursor=nonsense!", "cursor"),
            ("sort=title&cursor=bnVsbA", "cursor"),
            ($"sort=-title&cursor={byTitle}", "cursor"),
            ($"cursor={byTitle}", "cursor"),
            ($"sort=title&before={newest.NextBefore}", "before"),
            ($"before={newest.NextBefore}&cursor={newest.NextCursor}", "before"),
        })
        {
            var response = await DeskManager.GetAsync($"{WorkItems}?{query}");
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{query}: {response.StatusCode}");
            var problem = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
            Assert.True(problem["errors"]!.AsObject().ContainsKey(field), query);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{WorkItems}/export?sort=nope")).StatusCode);
        var csv = await (await DeskManager.GetAsync($"{WorkItems}/export?{filter}&sort=-priority")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("_low", csv.Split('\n')[1], StringComparison.Ordinal);
    }
}
