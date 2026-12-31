using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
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

        _factory = postgres.Host;
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "cmdb-manager", "itsm-cmdb-managers");

    private ApiClient Agent => new(_http!, "cmdb-agent", "itsm-agents");

    private ApiClient DeskManager => new(_http!, "cmdb-desk", "itsm-desk-managers");

    private ApiClient Requester => new(_http!, "cmdb-requester");

    private ApiClient Auditor => new(_http!, "cmdb-auditor", "itsm-auditors");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Integration(string clientId) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    private async Task<ApiClient> RegisterAsync(params string[] permissions)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return Integration(clientId);
    }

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

    [Fact]
    public async Task Integrations_sync_items_by_their_own_ids()
    {
        _postgres.SkipIfUnavailable();
        var discovery = await RegisterAsync("cmdb.read", "cmdb.manage");
        var other = await RegisterAsync("cmdb.read", "cmdb.manage");
        var url = $"{Items}/external/host-{Token()}";

        var (created, etag) = await ReadAsync(await discovery.PutAsync(url, new { typeKey = "server", name = "web-01" }), HttpStatusCode.Created);
        Assert.Equal("web-01", created.Name);
        Assert.NotNull(created.ExternalSource);
        Assert.Equal(url[(url.LastIndexOf('/') + 1)..], created.ExternalId);

        // Syncing again replaces the same item; If-Match is optional but enforced when sent.
        var (updated, _) = await ReadAsync(await discovery.PutAsync(url, new { name = "web-01.corp", status = "Inactive" }));
        Assert.Equal((created.Id, "web-01.corp", CiStatus.Inactive), (updated.Id, updated.Name, updated.Status));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await discovery.SendIfMatchAsync(HttpMethod.Put, url, new { name = "x" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await discovery.SendIfMatchAsync(HttpMethod.Put, $"{url}-new", new { typeKey = "server", name = "x" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await discovery.PutAsync(url, new { typeKey = "application", name = "x" })).StatusCode);
        Assert.Equal(updated.Id, (await ReadAsync(await discovery.GetAsync(url))).Item.Id);

        // Ids are namespaced per integration: another one gets its own item and can't see this one.
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        var (theirs, _) = await ReadAsync(await other.PutAsync(url, new { typeKey = "application", name = "Theirs" }), HttpStatusCode.Created);
        Assert.NotEqual(created.Id, theirs.Id);
        Assert.Equal("web-01.corp", (await ReadAsync(await Manager.GetAsync($"{Items}/{created.Id}"))).Item.Name);
    }

    [Fact]
    public async Task Integrations_sync_many_items_in_one_batch()
    {
        _postgres.SkipIfUnavailable();
        var discovery = await RegisterAsync("cmdb.read", "cmdb.manage");
        var path = $"{Items}/external";
        var (a, b, c) = ($"host-{Token()}", $"host-{Token()}", $"host-{Token()}");

        var first = await discovery.PostAsync(path, new
        {
            items = new object[]
            {
                new { externalId = a, item = new { typeKey = "server", name = "web-01" } },
                new { externalId = b, item = new { typeKey = "server", name = " " } },
                new { externalId = c, item = new { typeKey = "server", name = "web-02" } },
            },
        });
        Assert.True(first.StatusCode == HttpStatusCode.OK, await first.Content.ReadAsStringAsync(Ct));
        var results = (await first.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items;
        Assert.Equal([CiBatchUpsertOutcome.Created, CiBatchUpsertOutcome.Failed, CiBatchUpsertOutcome.Created], results.Select(r => r.Outcome));
        Assert.Contains("name", results[1].Errors!.Keys);

        // A failed entry (fields its type rejects, after the item was loaded) leaves nothing behind for the next entry to save.
        var second = await discovery.PostAsync(path, new
        {
            items = new object[]
            {
                new { externalId = c, item = (object)new { name = "mutated", ext = new { notAField = 1 } } },
                new { externalId = a, item = (object)new { name = "web-01.corp" } },
                new { externalId = $"host-{Token()}", item = (object)new { typeKey = "application", name = "app" } },
            },
        });
        var again = (await second.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items;
        Assert.Equal([CiBatchUpsertOutcome.Failed, CiBatchUpsertOutcome.Updated, CiBatchUpsertOutcome.Created], again.Select(r => r.Outcome));
        Assert.Equal(results[0].ItemId, again[1].ItemId);
        Assert.Equal("web-02", (await ReadAsync(await Manager.GetAsync($"{Items}/{results[2].ItemId}"))).Item.Name);
        Assert.Equal("web-01.corp", (await ReadAsync(await Manager.GetAsync($"{Items}/{results[0].ItemId}"))).Item.Name);
        var typeChange = await discovery.PostAsync(path, new { items = new object[] { new { externalId = c, item = new { typeKey = "application", name = "x" } } } });
        Assert.Equal(CiBatchUpsertOutcome.Failed, Assert.Single((await typeChange.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items).Outcome);

        var one = new { items = new object[] { new { externalId = a, item = new { name = "x" } } } };
        var repeated = new { items = new object[] { new { externalId = a, item = new { name = "x" } }, new { externalId = a, item = new { name = "y" } } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await discovery.PostAsync(path, repeated)).StatusCode);
        var missingIds = await discovery.PostAsync(path, new { items = new object?[] { new { item = new { name = "x" } }, new { item = new { name = "y" } }, null } });
        Assert.True(missingIds.StatusCode == HttpStatusCode.OK, await missingIds.Content.ReadAsStringAsync(Ct));
        Assert.All((await missingIds.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items, r => Assert.Equal(CiBatchUpsertOutcome.Failed, r.Outcome));
        var tooMany = new { items = Enumerable.Range(0, 101).Select(i => new { externalId = $"n-{i}", item = new { typeKey = "server", name = "x" } }).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await discovery.PostAsync(path, tooMany)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.PostAsync(path, one)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await RegisterAsync("cmdb.read")).PostAsync(path, one)).StatusCode);
    }

    [Fact]
    public async Task Only_integrations_with_cmdb_manage_sync_valid_ids()
    {
        _postgres.SkipIfUnavailable();
        var url = $"{Items}/external/host-{Token()}";
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.PutAsync(url, new { typeKey = "server", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.GetAsync(url)).StatusCode);

        var reader = await RegisterAsync("cmdb.read");
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsync(url, new { typeKey = "server", name = "x" })).StatusCode);

        var discovery = await RegisterAsync("cmdb.read", "cmdb.manage");
        Assert.Equal(HttpStatusCode.BadRequest, (await discovery.PutAsync($"{Items}/external/%20padded", new { typeKey = "server", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await discovery.PutAsync($"{Items}/external/{new string('x', 201)}", new { typeKey = "server", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await discovery.PutAsync(url, new { typeKey = "server", name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await discovery.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_syncs_of_one_id_make_one_item()
    {
        _postgres.SkipIfUnavailable();
        var discovery = await RegisterAsync("cmdb.read", "cmdb.manage");
        var url = $"{Items}/external/race-{Token()}";

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => discovery.PutAsync(url, new { typeKey = "server", name = $"Attempt {i}" })));

        foreach (var r in responses) { Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}"); }
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id));
        Assert.Single(ids.Distinct());
    }

    [Fact]
    public async Task Only_the_owning_integration_changes_a_synced_item()
    {
        _postgres.SkipIfUnavailable();
        var owner = await RegisterAsync("cmdb.read", "cmdb.manage");
        var other = await RegisterAsync("cmdb.read", "cmdb.manage");
        var (item, etag) = await ReadAsync(await owner.PutAsync($"{Items}/external/host-{Token()}", new { typeKey = "server", name = "owned" }), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Forbidden, (await other.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Id}", new { name = "hijacked" }, etag)).StatusCode);
        var (byOwner, ownerEtag) = await ReadAsync(await owner.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Id}", new { name = "renamed" }, etag));
        Assert.Equal("renamed", byOwner.Name);

        // People with cmdb.manage can still correct it.
        Assert.Equal("fixed", (await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Id}", new { name = "fixed" }, ownerEtag))).Item.Name);
    }

    [Fact]
    public async Task Imports_are_validated_row_by_row_and_saved_all_or_nothing()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        var existing = await CreateAsync("server", $"db-01 {token}");
        const string Import = $"{Items}/import";
        object[] Rows(params object[] extra) =>
        [
            new { typeKey = "server", name = $"app-01 {token}", description = "From the spreadsheet" },
            new { typeKey = "server", name = $"DB-01 {token}" },
            .. extra,
        ];

        // One bad row refuses the whole import, with every problem placed by row.
        var refused = await Manager.PostAsync(Import, new { rows = Rows(new { typeKey = "nope", name = "x" }, new { typeKey = "server", name = " ", ext = new { notAField = 1 } }, new { typeKey = "server", name = $"app-01 {token}" }) });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ApiClient.Json, Ct);
        Assert.Contains("rows[2].typeKey", problem!.Errors.Keys);
        Assert.Contains("rows[3].name", problem.Errors.Keys);
        Assert.Contains("rows[4].name", problem.Errors.Keys);
        Assert.Empty((await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q=app-01 {token}")).Items);

        // A dry run reports what would happen; existing items (same type and name, any case) are left alone.
        var dry = await Manager.PostAsync(Import, new { rows = Rows(), dryRun = true });
        var preview = (await dry.Content.ReadFromJsonAsync<CiImportResult>(ApiClient.Json, Ct))!;
        Assert.Equal((true, 1, 1), (preview.DryRun, preview.Created, preview.Existing));
        Assert.Equal([CiImportOutcome.WouldCreate, CiImportOutcome.Existing], preview.Rows.Select(r => r.Outcome));
        Assert.Equal(existing.Id, preview.Rows[1].Id);
        Assert.Empty((await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q=app-01 {token}")).Items);

        var done = (await (await Manager.PostAsync(Import, new { rows = Rows() })).Content.ReadFromJsonAsync<CiImportResult>(ApiClient.Json, Ct))!;
        Assert.Equal((false, 1, 1), (done.DryRun, done.Created, done.Existing));
        var created = Assert.Single((await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q=app-01 {token}")).Items);
        Assert.Equal(done.Rows[0].Id, created.Id);

        // Running it again changes nothing; only CMDB managers import.
        var again = (await (await Manager.PostAsync(Import, new { rows = Rows() })).Content.ReadFromJsonAsync<CiImportResult>(ApiClient.Json, Ct))!;
        Assert.Equal((0, 2), (again.Created, again.Existing));
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(Import, new { rows = Rows() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Import, new { rows = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task History_says_who_changed_what_to_holders_of_its_permission()
    {
        _postgres.SkipIfUnavailable();
        const string items = "/api/v1/cmdb/items";
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var manager = new ApiClient(_http!, "history-manager", "itsm-cmdb-managers");
        var key = $"hist-{Guid.NewGuid():N}"[..20];
        var group = await (await root.PostAsync("/api/v1/groups", new { key, name = "History team" })).Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct);
        var created = await manager.PostAsync(items, new { typeKey = "server", name = "old name", ext = new { manufacturer = "Dell" } });
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["id"]!.GetValue<Guid>();
        var url = $"{items}/{id}";
        var update = new { name = "new name", status = "Inactive", ownerGroupId = group!["id"]!.GetValue<Guid>(), ext = new { manufacturer = "HP" } };
        Assert.Equal(HttpStatusCode.OK, (await manager.SendIfMatchAsync(HttpMethod.Put, url, update, created.Headers.ETag!.ToString())).StatusCode);

        // The list has what its columns can show, with the group by name.
        var listed = Assert.Single((await manager.GetJsonAsync<ConfigurationItemPage>(items)).Items, i => i.Id == id);
        Assert.Equal(("History team", "HP"), (listed.OwnerGroup?.Name, (string?)listed.Ext["manufacturer"]));

        // Reading the item isn't enough, and the audit log itself stays closed to those who see the history.
        var reader = new ApiClient(_http!, "history-reader");
        var role = $"reader_{Guid.NewGuid():N}"[..20];
        Assert.Equal(HttpStatusCode.Created, (await root.PostAsync("/api/v1/roles", new { key = role, name = role, grants = new[] { new { permission = "cmdb.read" } } })).StatusCode);
        await RoleSetup.AssignAsync(root, reader, role);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync($"{url}/history")).StatusCode);

        var agent = new ApiClient(_http!, "history-agent", "itsm-agents");
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/v1/audit")).StatusCode);
        var history = await agent.GetJsonAsync<CiHistoryPage>($"{url}/history");
        Assert.Equal([CiHistoryEntryKind.Changed, CiHistoryEntryKind.Created], history.Items.Select(e => e.Kind));
        Assert.All(history.Items, e => Assert.Equal(CiHistoryActorKind.Person, e.Actor.Kind));
        Assert.All(history.Items, e => Assert.NotNull(e.Actor.PersonId));
        var changes = history.Items[0].Changes.ToDictionary(c => c.Field);
        Assert.Equal(["ext.manufacturer", "name", "ownerGroupId", "status"], changes.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(("Dell", "HP"), ((string?)changes["ext.manufacturer"].Old, (string?)changes["ext.manufacturer"].New));
        Assert.Equal((null, "History team"), (changes["ownerGroupId"].OldDisplay, changes["ownerGroupId"].NewDisplay));

        var first = await agent.GetJsonAsync<CiHistoryPage>($"{url}/history?limit=1");
        var second = await agent.GetJsonAsync<CiHistoryPage>($"{url}/history?limit=1&before={first.NextBefore}");
        Assert.Equal(CiHistoryEntryKind.Created, Assert.Single(second.Items).Kind);
        Assert.Null(second.NextBefore);

        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"{items}/{Guid.NewGuid()}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.GetAsync($"{url}/history?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "history-nobody").GetAsync($"{url}/history")).StatusCode);
    }
}
