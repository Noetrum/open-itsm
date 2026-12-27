using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class WorkItemCommandsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Actions = "/api/v1/commands";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemCommandsTests(PostgresFixture postgres)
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

    private ApiClient ConfigAdmin => new(_http!, "qa-config", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "qa-agent", "itsm-agents");

    private ApiClient DeskManager => new(_http!, "qa-desk", "itsm-desk-managers");

    private ApiClient Requester => new(_http!, "qa-requester");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("qa");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Quick", parentKey = "incident" })).StatusCode);
        return type;
    }

    private async Task<WorkItemCommandDto> CreateActionAsync(string key, string typeKey, object patch, int order = 0, bool isActive = true)
    {
        var response = await ConfigAdmin.PostAsync(Actions, new { key, typeKey, name = $"Action {key}", patch, order, isActive });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<WorkItemCommandDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Agents_list_the_active_actions_of_a_type_and_its_ancestors_and_apply_them_as_edits()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var own = await CreateActionAsync(Unique("urgent"), type, new { priority = 1 }, order: 2);
        var inherited = await CreateActionAsync(Unique("inherited"), "incident", new { priority = 2 }, order: 1);
        await CreateActionAsync(Unique("off"), type, new { priority = 3 }, isActive: false);
        var otherType = await CreateTypeAsync();

        var listed = await Agent.GetJsonAsync<List<WorkItemCommandDto>>($"/api/v1/types/{type}/commands");
        // Other tests add actions for incident too; these two keep their relative order.
        var mine = listed.Where(a => a.Key == own.Key || a.TypeKey == type || a.Key == inherited.Key).Select(a => a.Key).ToList();
        Assert.Equal([inherited.Key, own.Key], mine);
        Assert.DoesNotContain(await Agent.GetJsonAsync<List<WorkItemCommandDto>>($"/api/v1/types/{otherType}/commands"), a => a.Key == own.Key);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync("/api/v1/types/no_such_type/commands")).StatusCode);

        // Applying is a normal edit by whoever clicks, within their own access.
        var created = await Requester.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Printer on fire" });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var current = await DeskManager.GetAsync($"/api/v1/work-items/{item.Id}");
        var applied = await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", own.Patch.ToJsonString(), current.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(1, (await applied.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Priority);
    }

    [Fact]
    public async Task Actions_carry_an_optional_note_that_defaults_to_internal()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();

        var withNote = await ConfigAdmin.PostAsync(Actions, new { key = Unique("vendor"), typeKey = type, name = "Pending vendor", patch = new { priority = 3 }, noteTemplate = "  Waiting on the vendor.  " });
        var note = await withNote.Content.ReadFromJsonAsync<WorkItemCommandDto>(ApiClient.Json, Ct);
        Assert.Equal(HttpStatusCode.Created, withNote.StatusCode);
        Assert.Equal(("Waiting on the vendor.", NoteVisibility.Internal), (note!.NoteTemplate, note.NoteVisibility));

        // A note alone is an action; nothing at all isn't.
        var noteOnly = await ConfigAdmin.PostAsync(Actions, new { key = Unique("chased"), typeKey = type, name = "Chased", patch = new { }, noteTemplate = "Chased the requester.", noteVisibility = "Public" });
        Assert.Equal(HttpStatusCode.Created, noteOnly.StatusCode);
        Assert.Equal(NoteVisibility.Public, (await noteOnly.Content.ReadFromJsonAsync<WorkItemCommandDto>(ApiClient.Json, Ct))!.NoteVisibility);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Actions, new { key = Unique("empty"), typeKey = type, name = "Empty", patch = new { }, noteTemplate = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Actions, new { key = Unique("long"), typeKey = type, name = "Long", patch = new { priority = 1 }, noteTemplate = new string('x', 4001) })).StatusCode);

        // Clearing the template on update removes the note.
        var current = await ConfigAdmin.GetAsync($"{Actions}/{note.Key}");
        var cleared = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, $"{Actions}/{note.Key}", new { typeKey = type, name = "Pending vendor", patch = new { priority = 3 } }, current.Headers.ETag!.Tag);
        Assert.Null((await cleared.Content.ReadFromJsonAsync<WorkItemCommandDto>(ApiClient.Json, Ct))!.NoteTemplate);
    }

    [Fact]
    public async Task Creating_changing_and_deleting_a_command_is_audited()
    {
        _postgres.SkipIfUnavailable();
        var command = await CreateActionAsync(Unique("audited"), "incident", new { priority = 2 });
        var url = $"{Actions}/{command.Key}";
        var etag = (await ConfigAdmin.GetAsync(url)).Headers.ETag!.Tag;
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, new { typeKey = "incident", name = command.Name, patch = new { priority = 1 } }, etag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, updated.Headers.ETag!.Tag)).StatusCode);

        var auditor = new ApiClient(_http!, "qa-auditor", "itsm-auditors");
        var log = await auditor.GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=servicedesk.command&entityId={command.Id}");
        var entries = log["items"]!.AsArray();
        Assert.Equal(["Deleted", "Updated", "Created"], entries.Select(e => (string?)e!["action"]));
        Assert.All(entries, e => Assert.Equal("qa-config", (string?)e!["actorId"]));
        var priority = Assert.Single(entries[1]!["changes"]!.AsArray(), c => (string?)c!["path"] == "patch.priority")!;
        Assert.Equal((2, 1), ((int)priority["old"]!, (int)priority["new"]!));
    }

    [Fact]
    public async Task Only_configuration_admins_manage_actions_and_only_staff_list_them()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var body = new { key = Unique("x"), typeKey = type, name = "x", patch = new { priority = 1 } };
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(Actions, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync(Actions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.GetAsync($"/api/v1/types/{type}/commands")).StatusCode);
    }

    [Fact]
    public async Task Actions_set_only_editable_fields_and_change_with_if_match()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        async Task<JsonObject> ErrorsAsync(object patch, string? key = null, string? typeKey = null)
        {
            var response = await ConfigAdmin.PostAsync(Actions, new { key = key ?? Unique("bad"), typeKey = typeKey ?? type, name = "Bad", patch });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["errors"]!.AsObject();
        }

        Assert.Contains("patch", (await ErrorsAsync(new { title = "Overwritten" })).Select(p => p.Key));
        Assert.Contains("patch", (await ErrorsAsync(new { description = "Overwritten" })).Select(p => p.Key));
        Assert.Contains("patch", (await ErrorsAsync(new { })).Select(p => p.Key));
        Assert.Contains("patch", (await ErrorsAsync(new { ext = "not an object" })).Select(p => p.Key));
        Assert.Contains("key", (await ErrorsAsync(new { priority = 1 }, key: "Bad Key")).Select(p => p.Key));
        Assert.Contains("typeKey", (await ErrorsAsync(new { priority = 1 }, typeKey: "server")).Select(p => p.Key));

        // The size limit counts characters as written, not JSON escapes of non-ASCII text.
        await CreateActionAsync(Unique("accents"), type, new { ext = new { note = new string('é', 1500) } });
        Assert.Contains("patch", (await ErrorsAsync(new { ext = new { note = new string('é', 4100) } })).Select(p => p.Key));

        var action = await CreateActionAsync(Unique("pending"), type, new { status = "pending", impact = 2 });
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.PostAsync(Actions, new { key = action.Key, typeKey = type, name = "Again", patch = new { priority = 1 } })).StatusCode);

        var url = $"{Actions}/{action.Key}";
        var update = new { typeKey = type, name = "Renamed", patch = new { priority = 2 }, order = 5, isActive = false };
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await ConfigAdmin.PutAsync(url, update)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, "\"1\"")).StatusCode);
        var etag = (await ConfigAdmin.GetAsync(url)).Headers.ETag!.ToString();
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, etag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var saved = (await updated.Content.ReadFromJsonAsync<WorkItemCommandDto>(ApiClient.Json, Ct))!;
        Assert.Equal(("Renamed", false, 5, 2), (saved.Name, saved.IsActive, saved.Order, saved.Patch["priority"]!.GetValue<int>()));
        Assert.DoesNotContain(await Agent.GetJsonAsync<List<WorkItemCommandDto>>($"/api/v1/types/{type}/commands"), a => a.Key == action.Key);

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, updated.Headers.ETag!.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync(url)).StatusCode);
    }
}
