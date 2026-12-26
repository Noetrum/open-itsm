using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Value lists and per-type lifecycles end to end against real Postgres: ETags backed by xmin, list-backed
/// fields, and work items following their type's lifecycle.
/// </summary>
public sealed class ValueListsAndLifecyclesTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ValueListsAndLifecyclesTests(PostgresFixture postgres)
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

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "agent-1", "itsm-agents");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private static readonly object[] TriageValues =
    [
        new { key = "triage", label = "Triage", stateCategory = "New" },
        new { key = "working", label = "Working", stateCategory = "Active" },
        new { key = "done", label = "Done", stateCategory = "Closed" },
    ];

    private async Task<string> CreateListAsync(string prefix, object[] items)
    {
        var key = Unique(prefix);
        var response = await ConfigAdmin.PostAsync("/api/v1/lists", new { key, name = "List", items });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Assert.NotNull(response.Headers.ETag);
        return key;
    }

    [Fact]
    public async Task Lists_are_managed_with_etags_that_move_when_only_values_change()
    {
        _postgres.SkipIfUnavailable();
        var key = await CreateListAsync("sev", [new { key = "low", label = "Low" }, new { key = "high", label = "High" }]);

        var read = await Agent.GetAsync($"/api/v1/lists/{key}");
        var etag = read.Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        // Only a value's label changes, so the list row itself is untouched unless the service forces the update.
        var relabel = new { name = "List", items = new object[] { new { key = "low", label = "Minor" }, new { key = "high", label = "High" } } };
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/lists/{key}", relabel, etag);
        var stale = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/lists/{key}", relabel, etag);
        var noEtag = await ConfigAdmin.PutAsync($"/api/v1/lists/{key}", relabel);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(etag, updated.Headers.ETag!.ToString());
        Assert.Equal("Minor", (await updated.Content.ReadFromJsonAsync<ValueListDto>(ApiClient.Json, Ct))!.Values[0].Label);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((HttpStatusCode)428, noEtag.StatusCode);

        var deleted = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/lists/{key}", null, updated.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync($"/api/v1/lists/{key}")).StatusCode);
    }

    [Fact]
    public async Task Only_metadata_managers_change_lists_and_lifecycles()
    {
        _postgres.SkipIfUnavailable();

        var create = await Agent.PostAsync("/api/v1/lists", new { key = Unique("nope"), name = "x", items = new[] { new { key = "a", label = "A" } } });
        var lifecycle = await Agent.PutAsync("/api/v1/types/incident/lifecycle", new { statusListKey = "work_item_status", initialStatus = "new" });
        var core = await Alice.GetJsonAsync<ValueListDto>("/api/v1/lists/work_item_status");
        var coreEdit = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, "/api/v1/lists/work_item_status", new { name = "x", items = new[] { new { key = "new", label = "N" } } }, "\"1\"");

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, lifecycle.StatusCode);
        Assert.True(core.IsCore);
        Assert.Equal(HttpStatusCode.Conflict, coreEdit.StatusCode);
    }

    [Fact]
    public async Task Renaming_a_list_moves_its_fields_and_lifecycles_with_it()
    {
        _postgres.SkipIfUnavailable();
        var list = await CreateListAsync("ren", TriageValues);
        var type = Unique("renamed");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Renamed", parentKey = "incident" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "stage", label = "Stage", type = "Choice", listKey = list })).StatusCode);
        var lifecycle = await ConfigAdmin.PutAsync($"/api/v1/types/{type}/lifecycle", new
        {
            statusListKey = list,
            initialStatus = "triage",
            transitions = new Dictionary<string, string[]> { ["triage"] = ["working"], ["working"] = ["done"] },
        });
        Assert.Equal(HttpStatusCode.OK, lifecycle.StatusCode);
        var other = await CreateListAsync("taken", TriageValues);
        var etag = (await ConfigAdmin.GetAsync($"/api/v1/lists/{list}")).Headers.ETag!.ToString();
        var newKey = Unique("moved");

        var noEtag = await ConfigAdmin.PostAsync($"/api/v1/lists/{list}/rename", new { key = newKey });
        var agent = await Agent.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{list}/rename", new { key = newKey }, etag);
        var taken = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{list}/rename", new { key = other }, etag);
        var invalid = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{list}/rename", new { key = "Not A Key" }, etag);
        var renamed = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{list}/rename", new { key = newKey }, etag);
        var stale = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{newKey}/rename", new { key = Unique("again") }, etag);

        Assert.Equal(HttpStatusCode.PreconditionRequired, noEtag.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, agent.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True(renamed.StatusCode == HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var moved = (await renamed.Content.ReadFromJsonAsync<ValueListDto>(ApiClient.Json, Ct))!;
        Assert.Equal(newKey, moved.Key);
        Assert.Equal([$"field {type}.stage", $"lifecycle of {type}"], moved.UsedBy.Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync($"/api/v1/lists/{list}")).StatusCode);
        Assert.Equal(newKey, (await Alice.GetJsonAsync<LifecycleDto>($"/api/v1/types/{type}/lifecycle")).StatusListKey);
        var created = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Still works", ext = new { stage = "working" } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Lists_behind_built_in_fields_keep_their_keys()
    {
        _postgres.SkipIfUnavailable();
        var etag = (await ConfigAdmin.GetAsync("/api/v1/lists/incident_category")).Headers.ETag!.ToString();

        var rename = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, "/api/v1/lists/incident_category/rename", new { key = Unique("mine") }, etag);
        var core = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, "/api/v1/lists/work_item_status/rename", new { key = Unique("mine") }, "\"1\"");

        Assert.Equal(HttpStatusCode.Conflict, rename.StatusCode);
        Assert.Contains("built-in field", await rename.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, core.StatusCode);
    }

    [Fact]
    public async Task List_backed_fields_accept_active_values_and_lists_in_use_cannot_be_deleted()
    {
        _postgres.SkipIfUnavailable();
        var list = await CreateListAsync("cat", [new { key = "hardware", label = "Hardware" }, new { key = "legacy", label = "Legacy", isActive = false }]);
        var type = Unique("listed");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Listed", parentKey = "incident" })).StatusCode);
        var field = await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "category", label = "Category", type = "Choice", listKey = list });
        Assert.Equal(HttpStatusCode.Created, field.StatusCode);

        var schema = await Alice.GetJsonAsync<ResolvedTypeDto>($"/api/v1/types/{type}");
        var ok = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Laptop broken", ext = new { category = "hardware" } });
        var inactive = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Old thing", ext = new { category = "legacy" } });
        var etag = (await ConfigAdmin.GetAsync($"/api/v1/lists/{list}")).Headers.ETag!.ToString();
        var delete = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/lists/{list}", null, etag);

        Assert.Equal(["Hardware", "Legacy"], schema.Fields.Single(f => f.Key == "category").Choices.Select(c => c.Label));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
    }

    [Fact]
    public async Task Work_items_follow_their_types_lifecycle_and_lifecycle_changes_are_audited()
    {
        _postgres.SkipIfUnavailable();
        var list = await CreateListAsync("tri", TriageValues);
        var type = Unique("triaged");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Triaged", parentKey = "incident" })).StatusCode);

        var set = await ConfigAdmin.PutAsync($"/api/v1/types/{type}/lifecycle", new
        {
            statusListKey = list,
            initialStatus = "triage",
            transitions = new Dictionary<string, string[]> { ["triage"] = ["working"], ["working"] = ["done"] },
        });
        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync(Ct));
        var lifecycle = await set.Content.ReadFromJsonAsync<LifecycleDto>(ApiClient.Json, Ct);
        Assert.Equal((type, false, "triage"), (lifecycle!.DeclaredOn, lifecycle.IsCore, lifecycle.InitialStatus));
        Assert.NotNull(set.Headers.ETag);

        var created = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Suspicious login" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        Assert.Equal(("triage", "Triage", StateCategory.New), (item.Status, item.StatusLabel, item.StateCategory));

        var skip = await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"status":"done"}""", created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, skip.StatusCode);

        var working = await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"status":"working"}""", created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, working.StatusCode);
        var done = await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"status":"done","resolutionCode":"solved_permanently"}""", working.Headers.ETag!.ToString());
        var closed = (await done.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        Assert.Equal((StateCategory.Closed, "Done"), (closed.StateCategory, closed.StatusLabel));
        Assert.NotNull(closed.ClosedAt);

        var audit = await Auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=metadata.lifecycle");
        Assert.Contains(audit.Items, e => e.Changes.Any(c => c.Path == "typeKey" && c.New?.ToString() == type));

        var removed = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/types/{type}/lifecycle", null, set.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var inherited = await Alice.GetAsync($"/api/v1/types/{type}/lifecycle");
        Assert.Null(inherited.Headers.ETag);
        Assert.True((await inherited.Content.ReadFromJsonAsync<LifecycleDto>(ApiClient.Json, Ct))!.IsCore);
    }

    [Fact]
    public async Task Built_in_itil_fields_come_with_editable_lists_that_cant_be_deleted()
    {
        _postgres.SkipIfUnavailable();

        // Every signed-in user sees the fields and their choices, so forms can render them.
        var incident = await Alice.GetJsonAsync<JsonObject>("/api/v1/types/incident");
        var fields = incident["coreFields"]!.AsArray().Select(f => f!["path"]!.GetValue<string>()).ToList();
        Assert.Contains("severity", fields);
        Assert.DoesNotContain("requestedForId", fields);
        var subcategory = incident["coreFields"]!.AsArray().Single(f => f!["path"]!.GetValue<string>() == "subcategory")!;
        Assert.Equal("category", subcategory["parentPath"]!.GetValue<string>());
        Assert.Contains(subcategory["choices"]!.AsArray(), c => c!["key"]!.GetValue<string>() == "vpn" && c["parentKey"]!.GetValue<string>() == "network");
        var request = await Alice.GetJsonAsync<JsonObject>("/api/v1/types/service_request");
        Assert.DoesNotContain(request["coreFields"]!.AsArray(), f => f!["path"]!.GetValue<string>() == "severity");

        // Admins edit the seeded lists like any other, including dependent values that repeat a label under another parent.
        var path = "/api/v1/lists/incident_subcategory";
        var current = await ConfigAdmin.GetAsync(path);
        var list = (await current.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!;
        var items = list["values"]!.AsArray()
            .Select(v => (object)new { key = v!["key"]!.GetValue<string>(), label = v["label"]!.GetValue<string>(), parentKey = v["parentKey"]?.GetValue<string>() })
            .Append(new { key = Unique("other_hw"), label = "Other", parentKey = "hardware" })
            .Append(new { key = Unique("other_net"), label = "Other", parentKey = "network" })
            .ToList();
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, path, new { name = "Incident subcategories", items }, current.Headers.ETag!.ToString());
        Assert.True(updated.StatusCode == HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(Ct));

        var duplicate = items.Append(new { key = Unique("other_hw2"), label = "Other", parentKey = "hardware" }).ToList();
        var refused = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, path, new { name = "Incident subcategories", items = duplicate }, updated.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var delete = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, "/api/v1/lists/incident_category", null, (await ConfigAdmin.GetAsync("/api/v1/lists/incident_category")).Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Contains("built-in field incident.category", await delete.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
