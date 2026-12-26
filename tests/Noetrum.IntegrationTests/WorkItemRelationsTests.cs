using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Links between work items (incident caused by a problem, fixed by a change), end to end against real Postgres.</summary>
public sealed class WorkItemRelationsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemRelationsTests(PostgresFixture postgres)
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

    private ApiClient DeskManager => new(_http!, "rel-desk", "itsm-desk-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task<JsonObject> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["errors"]!.AsObject();
    }

    private static async Task<WorkItemDto> CreateAsync(ApiClient client, string typeKey, string title) =>
        await ReadAsync<WorkItemDto>(await client.PostAsync(WorkItems, new { typeKey, title }), HttpStatusCode.Created);

    [Fact]
    public async Task Incidents_show_their_known_errors_workaround()
    {
        _postgres.SkipIfUnavailable();
        var incident = await CreateAsync(DeskManager, "incident", "VPN dropped again");
        var problem = await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new
        {
            typeKey = "problem",
            title = "VPN drops every Monday",
            workaround = "Reconnect after 9:05.",
            knownError = true,
        }), HttpStatusCode.Created);
        await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "CausedBy", targetId = problem.Id }));

        var other = Assert.Single(await DeskManager.GetJsonAsync<List<WorkItemRelationDto>>($"{WorkItems}/{incident.Id}/relations")).Other;
        Assert.Equal(("Reconnect after 9:05.", true), (other.Workaround, other.KnownError));
    }

    [Fact]
    public async Task Incidents_link_to_problems_and_problems_to_changes()
    {
        _postgres.SkipIfUnavailable();
        var incident = await CreateAsync(DeskManager, "incident", "VPN down");
        var problem = await CreateAsync(DeskManager, "problem", "VPN drops every Monday");
        var change = await CreateAsync(DeskManager, "change", "Replace the VPN gateway");

        var caused = await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "CausedBy", targetId = problem.Id }));
        Assert.Equal((WorkItemRelationKind.CausedBy, RelationDirection.Outgoing, problem.Number), (caused.Kind, caused.Direction, caused.Other.Number));
        await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{problem.Id}/relations", new { kind = "FixedBy", targetId = change.Id }));

        // Adding it again returns the same relation.
        var again = await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "CausedBy", targetId = problem.Id }));
        Assert.Equal(caused.Id, again.Id);

        // The problem sees both ends: the incident it caused and the change that fixes it.
        var fromProblem = await DeskManager.GetJsonAsync<List<WorkItemRelationDto>>($"{WorkItems}/{problem.Id}/relations");
        Assert.Equal(2, fromProblem.Count);
        Assert.Contains(fromProblem, r => r.Kind == WorkItemRelationKind.CausedBy && r.Direction == RelationDirection.Incoming && r.Other.Id == incident.Id);
        Assert.Contains(fromProblem, r => r.Kind == WorkItemRelationKind.FixedBy && r.Direction == RelationDirection.Outgoing && r.Other.Id == change.Id);

        // Removing works from either end.
        Assert.Equal(HttpStatusCode.NoContent, (await DeskManager.DeleteAsync($"{WorkItems}/{problem.Id}/relations/{caused.Id}")).StatusCode);
        Assert.Single(await DeskManager.GetJsonAsync<List<WorkItemRelationDto>>($"{WorkItems}/{problem.Id}/relations"));
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.DeleteAsync($"{WorkItems}/{incident.Id}/relations/{caused.Id}")).StatusCode);
    }

    [Fact]
    public async Task Kinds_only_join_the_right_types()
    {
        _postgres.SkipIfUnavailable();
        var incident = await CreateAsync(DeskManager, "incident", "Printer jam");
        var other = await CreateAsync(DeskManager, "incident", "Printer jam again");
        var request = await CreateAsync(DeskManager, "service_request", "New printer");
        var change = await CreateAsync(DeskManager, "change", "Swap printer");

        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "CausedBy", targetId = change.Id }))).ContainsKey("kind"));
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{request.Id}/relations", new { kind = "FixedBy", targetId = change.Id }))).ContainsKey("kind"));
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "DuplicateOf", targetId = request.Id }))).ContainsKey("kind"));
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "RelatedTo", targetId = incident.Id }))).ContainsKey("targetId"));
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "Mirrors", targetId = other.Id })).StatusCode);
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = 9, targetId = other.Id }))).ContainsKey("kind"));
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "RelatedTo", targetId = Guid.NewGuid() }))).ContainsKey("targetId"));

        await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{other.Id}/relations", new { kind = "DuplicateOf", targetId = incident.Id }));

        // RelatedTo reads the same both ways, so the reverse returns the existing link.
        var related = await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{incident.Id}/relations", new { kind = "RelatedTo", targetId = request.Id }));
        var reverse = await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{request.Id}/relations", new { kind = "RelatedTo", targetId = incident.Id }));
        Assert.Equal(related.Id, reverse.Id);
        Assert.Equal(RelationDirection.Incoming, reverse.Direction);
    }

    [Fact]
    public async Task Relations_respect_row_level_access()
    {
        _postgres.SkipIfUnavailable();
        var token = Guid.NewGuid().ToString("N")[..8];
        var requester = new ApiClient(_http!, $"rel-req-{token}");
        var mine = await CreateAsync(requester, "incident", "My laptop is slow");
        var problem = await CreateAsync(DeskManager, "problem", "Antivirus scan slows laptops");

        // Requesters can't edit relations, and can't link to items they can't read.
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsync($"{WorkItems}/{mine.Id}/relations", new { kind = "CausedBy", targetId = problem.Id })).StatusCode);

        await ReadAsync<WorkItemRelationDto>(await DeskManager.PostAsync($"{WorkItems}/{mine.Id}/relations", new { kind = "CausedBy", targetId = problem.Id }));

        // An agent edits the items of their group, but can't link them to items outside it.
        var key = $"rel-{token}";
        var groupResponse = await Root.PostAsync("/api/v1/groups", new { key, name = "Relations team", externalId = $"idp-{key}" });
        var groupId = (await ReadAsync<JsonObject>(groupResponse, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var agent = new ApiClient(_http!, $"rel-agent-{token}", $"itsm-agents,idp-{key}");
        var routed = await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Team incident", assignmentGroupId = groupId }), HttpStatusCode.Created);
        Assert.True((await ErrorsAsync(await agent.PostAsync($"{WorkItems}/{routed.Id}/relations", new { kind = "CausedBy", targetId = problem.Id }))).ContainsKey("targetId"));

        // A relation can only be removed through one of its own items.
        var link = (await DeskManager.GetJsonAsync<List<WorkItemRelationDto>>($"{WorkItems}/{mine.Id}/relations")).Single();
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.DeleteAsync($"{WorkItems}/{routed.Id}/relations/{link.Id}")).StatusCode);

        // The requester sees their incident but not the problem, so the relation is left out.
        Assert.Empty(await requester.GetJsonAsync<List<WorkItemRelationDto>>($"{WorkItems}/{mine.Id}/relations"));
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync($"{WorkItems}/{problem.Id}/relations")).StatusCode);
    }
}
