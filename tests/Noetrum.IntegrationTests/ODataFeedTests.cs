using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>The OData feed of work items for Excel and Power BI, against real Postgres.</summary>
public sealed class ODataFeedTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Feed = "/api/v1/odata";
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ODataFeedTests(PostgresFixture postgres)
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

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static string Items(string options) => $"{Feed}/WorkItems?{options}";

    /// <summary>Five items whose titles share a marker, with priorities 1 to 5.</summary>
    private async Task<string> CreateItemsAsync()
    {
        var marker = $"feed{Guid.NewGuid():N}";
        for (var priority = 1; priority <= 5; priority++)
        {
            await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = $"{marker} it's {priority}", description = "Not for reports", priority }));
        }

        return Uri.EscapeDataString($"contains(Title,'{marker} it''s')");
    }

    [Fact]
    public async Task The_feed_describes_itself_and_its_rows_match()
    {
        _postgres.SkipIfUnavailable();
        var filter = await CreateItemsAsync();
        var service = await ReadAsync<JsonObject>(await DeskManager.GetAsync(Feed));
        Assert.Equal("WorkItems", (string?)Assert.Single(service["value"]!.AsArray())!["url"]);

        var response = await DeskManager.GetAsync($"{Feed}/$metadata");
        Assert.Equal("application/xml", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("4.0", Assert.Single(response.Headers.GetValues("OData-Version")));
        XNamespace edm = "http://docs.oasis-open.org/odata/ns/edm";
        var columns = XDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).Descendants(edm + "Property").Select(p => (string)p.Attribute("Name")!).ToList();

        var page = await ReadAsync<JsonObject>(await DeskManager.GetAsync(Items($"$filter={filter}&$count=true")));
        Assert.Equal(5, (int)page["@odata.count"]!);
        Assert.Null(page["@odata.nextLink"]);
        Assert.All(page["value"]!.AsArray(), row => Assert.Equal(columns, row!.AsObject().Select(p => p.Key)));
        Assert.DoesNotContain("Not for reports", page.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("5", await (await DeskManager.GetAsync($"{Feed}/WorkItems/$count?$filter={filter}")).Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Following_the_links_reads_every_row_once()
    {
        _postgres.SkipIfUnavailable();
        var filter = await CreateItemsAsync();
        async Task<List<int>> ReadAllAsync(string options)
        {
            var read = new List<int>();
            for (string? next = Items(options); next is not null && read.Count < 20;)
            {
                var page = await ReadAsync<JsonObject>(await DeskManager.GetAsync(next));
                read.AddRange(page["value"]!.AsArray().Select(r => (int)r!["Priority"]!));
                next = (string?)page["@odata.nextLink"];
            }

            return read;
        }

        Assert.Equal([5, 4, 3, 2, 1], await ReadAllAsync($"$filter={filter}&$orderby=Priority desc&$select=Priority"));
        Assert.Equal([2, 3], await ReadAllAsync($"$filter={filter}&$orderby=Priority&$skip=1&$top=2"));
        Assert.Equal([1, 2], await ReadAllAsync($"$filter={filter} and Priority in (1,2)&$orderby=Priority"));
        Assert.Empty(await ReadAllAsync($"$filter={filter}&$top=0"));

        // How Power Query leaves out blanks.
        Assert.Equal(5, (await ReadAllAsync($"$filter={filter} and Priority ne null and ResolvedAt eq null")).Count);
        Assert.Empty(await ReadAllAsync($"$filter={filter} and ResolvedAt ne null"));
    }

    [Fact]
    public async Task Large_results_come_in_pages()
    {
        _postgres.SkipIfUnavailable();
        var filter = await CreateItemsAsync();
        var sample = await ReadAsync<JsonObject>(await DeskManager.GetAsync(Items($"$filter={filter}&$top=1&$select=Id")));
        Assert.EndsWith("$metadata#WorkItems(Id)", (string?)sample["@odata.context"], StringComparison.Ordinal);

        // Enough for a second page.
        var title = Uri.UnescapeDataString(filter).Split('\'')[1];
        foreach (var batch in Enumerable.Range(0, 520).Chunk(20))
        {
            var responses = await Task.WhenAll(batch.Select(n => DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = $"{title}'s {n}", priority = 3 })));
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        }

        var ids = new HashSet<string>();
        var pages = 0;
        for (string? next = Items($"$filter={filter}&$select=Id&$top=512"); next is not null; pages++)
        {
            var page = await ReadAsync<JsonObject>(await DeskManager.GetAsync(next));
            Assert.All(page["value"]!.AsArray(), r => Assert.True(ids.Add((string)r!["Id"]!)));
            next = (string?)page["@odata.nextLink"];
        }

        Assert.Equal((512, 2), (ids.Count, pages));
    }

    [Fact]
    public async Task Rows_a_person_cannot_read_are_neither_listed_nor_counted()
    {
        _postgres.SkipIfUnavailable();
        var filter = await CreateItemsAsync();
        var requester = new ApiClient(_http!, "feed-requester");
        Assert.Empty((await ReadAsync<JsonObject>(await requester.GetAsync(Items($"$filter={filter}"))))["value"]!.AsArray());
        Assert.Equal("0", await (await requester.GetAsync($"{Feed}/WorkItems/$count?$filter={filter}")).Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("$filter=Priority eq 'high'", 400)]
    [InlineData("$filter=State eq 'Nonsense'", 400)]
    [InlineData("$top=-1", 400)]
    [InlineData("$select=Description", 400)]
    [InlineData("$skiptoken=nonsense", 400)]
    [InlineData("$orderby=AssigneeName", 501)]
    [InlineData("$orderby=Priority,Title", 501)]
    [InlineData("$expand=Assignee", 501)]
    [InlineData("$apply=aggregate($count as N)", 501)]
    public async Task Queries_it_cannot_answer_are_refused(string options, int status)
    {
        _postgres.SkipIfUnavailable();
        var response = await DeskManager.GetAsync(Items(options));
        Assert.Equal(status, (int)response.StatusCode);
        Assert.False(string.IsNullOrEmpty((string?)(await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["error"]!["message"]));
    }

    [Fact]
    public async Task A_key_works_as_a_password_here_and_nowhere_else()
    {
        _postgres.SkipIfUnavailable();
        var filter = await CreateItemsAsync();
        var clientId = $"bi-{Guid.NewGuid():N}"[..20];
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "workitems.read");
        var issued = await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Power BI", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await ReadAsync<CreatedKey>(issued)).Key;

        async Task<HttpResponseMessage> GetAsync(string path, string? credentials, string scheme = "Basic")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (credentials is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue(scheme, scheme == "Basic" ? Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)) : credentials);
            }

            return await _http!.SendAsync(request, Ct);
        }

        // Still from allowed networks only.
        Assert.False((await GetAsync(Items($"$filter={filter}"), $"anyone:{key}")).IsSuccessStatusCode);
        await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" }));
        Assert.Equal(5, (await ReadAsync<JsonObject>(await GetAsync(Items($"$filter={filter}"), $"anyone:{key}")))["value"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(Feed, key, "Bearer")).StatusCode);

        // Excel asks for a user name and password only when told to.
        var anonymous = await GetAsync(Feed, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("Basic", Assert.Single(anonymous.Headers.WwwAuthenticate).Scheme);

        foreach (var wrong in new[] { $"anyone:{key}x", $"{key}:", "anyone:", key, "" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(Feed, wrong)).StatusCode);
        }

        foreach (var path in new[] { WorkItems, "/api/v1/me", "/api/v1/odatax" })
        {
            Assert.False((await GetAsync(path, $"anyone:{key}")).IsSuccessStatusCode, path);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(WorkItems, $"anyone:{key}")).StatusCode);
    }
}
