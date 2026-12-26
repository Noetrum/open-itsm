using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class CmdbTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "cmdb-manager", "itsm-cmdb-managers");

    private ApiClient Agent => new(_http!, "cmdb-agent", "itsm-agents");

    private ApiClient DeskManager => new(_http!, "cmdb-desk", "itsm-desk-managers");

    private ApiClient Requester => new(_http!, "cmdb-requester");

    private ApiClient Auditor => new(_http!, "cmdb-auditor", "itsm-auditors");

    private static string Token() => $"ci{Guid.NewGuid():N}"[..14];

    private static async Task<(ConfigurationItemDto Item, string ETag)> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return ((await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.ToString());
    }

    private async Task<ConfigurationItemDto> CreateAsync(string typeKey, string name) =>
        (await ReadAsync(await Manager.PostAsync(Items, new { typeKey, name }), HttpStatusCode.Created)).Item;

    [Fact]
    public async Task Cmdb_managers_maintain_typed_items_that_staff_can_read_and_requesters_cannot()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        var (server, etag) = await ReadAsync(await Manager.PostAsync(Items, new { typeKey = "server", name = $"web-01 {token}", description = "Front end" }), HttpStatusCode.Created);
        Assert.Equal(("server", "server", CiStatus.Active), (server.TypeKey, server.CoreTypeKey, server.Status));
        var app = await CreateAsync("application", $"Billing {token}");

        // Servers are computers: filtering by a type includes the types derived from it.
        var computers = await Agent.GetJsonAsync<ConfigurationItemPage>($"{Items}?type=computer&q={token}");
        Assert.Equal([server.Id], computers.Items.Select(i => i.Id));
        Assert.Equal(2, (await Agent.GetJsonAsync<ConfigurationItemPage>($"{Items}?q={token}")).Items.Count);

        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.GetAsync(Items)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.GetAsync($"{Items}/{server.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(Items, new { typeKey = "server", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{server.Id}", new { name = "x" }, etag)).StatusCode);

        // Only concrete configuration item types, valid fields and known values.
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "configuration_item", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "incident", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "server", name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "server", name = "x", status = 9 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "server", name = "x", ownerGroupId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Items, new { typeKey = "server", name = "x", ext = new { notAField = 1 } })).StatusCode);

        var url = $"{Items}/{server.Id}";
        var update = new { name = $"web-01 {token}", description = "Front end, rack 4", status = "Inactive" };
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PutAsync(url, update)).StatusCode);
        var (updated, _) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, url, update, etag));
        Assert.Equal(("Front end, rack 4", CiStatus.Inactive), (updated.Description, updated.Status));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Put, url, update, etag)).StatusCode);
        Assert.Equal(app.Id, Assert.Single((await Agent.GetJsonAsync<ConfigurationItemPage>($"{Items}?q={token}&status=Active")).Items).Id);
    }

    [Fact]
    public async Task Relationships_read_from_both_ends_and_refuse_duplicates_self_links_and_retired_items()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        var server = await CreateAsync("server", $"db-01 {token}");
        var app = await CreateAsync("application", $"Payroll {token}");
        var rel = $"{Items}/{app.Id}/relationships";

        var added = await Manager.PostAsync(rel, new { kind = "RunsOn", targetId = server.Id });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var relationship = (await added.Content.ReadFromJsonAsync<RelationshipDto>(ApiClient.Json, Ct))!;

        var fromApp = Assert.Single(await Agent.GetJsonAsync<List<RelationshipDto>>(rel));
        Assert.Equal((RelationshipKind.RunsOn, RelationshipDirection.Outgoing, server.Id), (fromApp.Kind, fromApp.Direction, fromApp.Other.Id));
        var fromServer = Assert.Single(await Agent.GetJsonAsync<List<RelationshipDto>>($"{Items}/{server.Id}/relationships"));
        Assert.Equal((RelationshipDirection.Incoming, app.Id), (fromServer.Direction, fromServer.Other.Id));

        Assert.Equal(HttpStatusCode.Conflict, (await Manager.PostAsync(rel, new { kind = "RunsOn", targetId = server.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(rel, new { kind = "RunsOn", targetId = app.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(rel, new { kind = 42, targetId = server.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(rel, new { kind = "DependsOn", targetId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(rel, new { kind = "DependsOn", targetId = server.Id })).StatusCode);

        var current = await Manager.GetAsync($"{Items}/{server.Id}");
        Assert.Equal(HttpStatusCode.OK, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{server.Id}", new { name = server.Name, status = "Retired" }, current.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.PostAsync(rel, new { kind = "DependsOn", targetId = server.Id })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.DeleteAsync($"/api/v1/cmdb/relationships/{relationship.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.DeleteAsync($"/api/v1/cmdb/relationships/{relationship.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.DeleteAsync($"/api/v1/cmdb/relationships/{relationship.Id}")).StatusCode);
        Assert.Empty(await Agent.GetJsonAsync<List<RelationshipDto>>(rel));
    }

    [Fact]
    public async Task Work_items_link_to_items_only_where_the_caller_may_edit_the_work_item()
    {
        _postgres.SkipIfUnavailable();
        var server = await CreateAsync("server", $"mail-01 {Token()}");
        var raised = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Mail is down", requesterId = await Requester.PersonIdAsync() });
        var incident = (await raised.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var links = $"/api/v1/work-items/{incident.Id}/configuration-items";

        // The agent can read the CMDB but not this (unassigned) incident: it looks like it doesn't exist.
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.PutAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync(links)).StatusCode);

        // Auditors read every incident and the CMDB, but linking changes the incident, which they can't.
        Assert.Equal(HttpStatusCode.NotFound, (await Auditor.PutAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Empty(await Auditor.GetJsonAsync<List<ConfigurationItemSummaryDto>>(links));

        // Requesters see their incident but not the CMDB.
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.GetAsync(links)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Equal(server.Id, Assert.Single(await DeskManager.GetJsonAsync<List<ConfigurationItemSummaryDto>>(links)).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.PutAsync($"{links}/{Guid.NewGuid()}")).StatusCode);

        // From the item's side, people see only the work items they may read.
        var serverLinks = $"{Items}/{server.Id}/work-items";
        Assert.Equal(incident.Number, Assert.Single(await DeskManager.GetJsonAsync<List<LinkedWorkItemDto>>(serverLinks)).Number);
        Assert.Empty(await Agent.GetJsonAsync<List<LinkedWorkItemDto>>(serverLinks));

        Assert.Equal(HttpStatusCode.NotFound, (await Agent.DeleteAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeskManager.DeleteAsync($"{links}/{server.Id}")).StatusCode);
        Assert.Empty(await DeskManager.GetJsonAsync<List<ConfigurationItemSummaryDto>>(links));

        var current = await Manager.GetAsync($"{Items}/{server.Id}");
        await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{server.Id}", new { name = server.Name, status = "Retired" }, current.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.Conflict, (await DeskManager.PutAsync($"{links}/{server.Id}")).StatusCode);
    }
}
