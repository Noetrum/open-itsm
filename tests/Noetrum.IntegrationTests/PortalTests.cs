using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>What the self-service portal relies on, as a person with only the Self-Service role.</summary>
public sealed class PortalTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public PortalTests(PostgresFixture postgres)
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

    private ApiClient Requester(string subject) => new(_http!, subject);

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static string MineFilter(Guid personId) => Uri.EscapeDataString($$"""{"==": [{"var": "requesterId"}, "{{personId}}"]}""");

    [Fact]
    public async Task Requesters_see_the_catalog_raise_requests_and_follow_only_their_own()
    {
        _postgres.SkipIfUnavailable();
        var pat = Requester($"pat-{Guid.NewGuid():N}"[..12]);
        var sam = Requester($"sam-{Guid.NewGuid():N}"[..12]);
        var patId = await pat.PersonIdAsync();
        var samId = await sam.PersonIdAsync();

        // The catalog comes from the type list, which every signed-in person can read.
        var types = await pat.GetJsonAsync<JsonArray>("/api/v1/types");
        Assert.Contains(types, t => t!["key"]!.GetValue<string>() == "service_request");

        var raised = await pat.PostAsync("/api/v1/work-items", new { typeKey = "service_request", title = "New monitor please" });
        Assert.True(raised.StatusCode == HttpStatusCode.Created, await raised.Content.ReadAsStringAsync(Ct));
        var request = (await raised.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        Assert.Equal(patId, request.Requester.Id);
        Assert.Equal(HttpStatusCode.Created, (await sam.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Sam's issue" })).StatusCode);

        // Something raised for Pat by the desk shows up in Pat's list too.
        var forPat = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Raised for Pat", requesterId = patId });
        Assert.Equal(HttpStatusCode.Created, forPat.StatusCode);

        var mine = await pat.GetJsonAsync<WorkItemPage>($"/api/v1/work-items?filter={MineFilter(patId)}");
        Assert.Equal(["New monitor please", "Raised for Pat"], mine.Items.Select(i => i.Title).Order(StringComparer.Ordinal));

        // Asking for someone else's requests returns nothing: row-level security still applies.
        Assert.Empty((await pat.GetJsonAsync<WorkItemPage>($"/api/v1/work-items?filter={MineFilter(samId)}")).Items);
    }
}
