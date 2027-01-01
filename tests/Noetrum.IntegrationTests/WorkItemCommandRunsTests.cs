using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Commands limited to roles, and commands run on one item or many, enforced by the server.</summary>
public sealed class WorkItemCommandRunsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Commands = "/api/v1/commands";
    private static readonly string[] UnknownRoles = ["no_such_role"];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemCommandRunsTests(PostgresFixture postgres)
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

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient ConfigAdmin => new(_http!, "run-config", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "run-agent", "itsm-agents");

    private ApiClient DeskManager => new(_http!, "run-desk", "itsm-desk-managers");

    private ApiClient Requester => new(_http!, "run-requester");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("run");
        await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Run", parentKey = "incident" }), HttpStatusCode.Created);
        return type;
    }

    private async Task<WorkItemCommandDto> CreateCommandAsync(string type, object patch, string[]? roles = null, string? note = null, string visibility = "Internal") =>
        await ReadAsync<WorkItemCommandDto>(
            await ConfigAdmin.PostAsync(Commands, new { key = Unique("cmd"), typeKey = type, name = "Command", patch, roles, noteTemplate = note, noteVisibility = visibility }), HttpStatusCode.Created);

    private async Task<WorkItemDto> CreateItemAsync(string type, string title = "Printer on fire") =>
        await ReadAsync<WorkItemDto>(await Requester.PostAsync("/api/v1/work-items", new { typeKey = type, title }), HttpStatusCode.Created);

    private static async Task<HttpResponseMessage> RunAsync(ApiClient by, Guid id, string key, string? note = null)
    {
        var etag = (await by.GetAsync($"/api/v1/work-items/{id}")).Headers.ETag!.ToString();
        return await by.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/work-items/{id}/commands/{key}", new { note }, etag);
    }

    private static async Task<int> NoteCountAsync(ApiClient by, Guid id) =>
        (await by.GetJsonAsync<JsonObject>($"/api/v1/work-items/{id}/notes"))["items"]!.AsArray().Count;

    [Fact]
    public async Task Only_holders_of_a_commands_roles_see_and_run_it()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var open = await CreateCommandAsync(type, new { priority = 2 });
        var limited = await CreateCommandAsync(type, new { priority = 1 }, ["team_lead", "service_desk_manager", "team_lead"]);
        Assert.Empty(open.Roles);
        Assert.Equal(["service_desk_manager", "team_lead"], limited.Roles);
        var item = await CreateItemAsync(type);

        foreach (var url in new[] { $"/api/v1/types/{type}/commands", "/api/v1/me/commands" })
        {
            Assert.Equal([open.Key], (await Agent.GetJsonAsync<List<WorkItemCommandDto>>(url)).Where(c => c.TypeKey == type).Select(c => c.Key));
            Assert.Equal(2, (await DeskManager.GetJsonAsync<List<WorkItemCommandDto>>(url)).Count(c => c.TypeKey == type));
        }

        // The same answer as for a command that doesn't exist, on every way to run it.
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/work-items/{item.Id}/commands/{limited.Key}", new { }, "\"1\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.PostAsync($"{Commands}/{limited.Key}/preview", new { workItemIds = new[] { item.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.PostAsync($"{Commands}/{limited.Key}/run", new { workItemIds = new[] { item.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.PostAsync($"{Commands}/{open.Key}/run", new { workItemIds = new[] { item.Id } })).StatusCode);

        Assert.Equal(1, (await ReadAsync<WorkItemDto>(await RunAsync(DeskManager, item.Id, limited.Key))).Priority);
    }

    [Fact]
    public async Task A_custom_role_assigned_to_a_person_counts()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var role = Unique("role");
        await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/roles", new { key = role, name = "Major incident manager", cloneFrom = "service_desk_manager" }), HttpStatusCode.Created);
        Assert.Contains(new RoleName(role, "Major incident manager"), await ConfigAdmin.GetJsonAsync<List<RoleName>>("/api/v1/command-roles"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync("/api/v1/command-roles")).StatusCode);

        var command = await CreateCommandAsync(type, new { priority = 1 }, [role]);
        var holder = new ApiClient(_http!, Unique("holder"));
        await RoleSetup.AssignAsync(Root, holder, role);
        Assert.Contains(await holder.GetJsonAsync<List<WorkItemCommandDto>>("/api/v1/me/commands"), c => c.Key == command.Key);
        Assert.DoesNotContain(await DeskManager.GetJsonAsync<List<WorkItemCommandDto>>("/api/v1/me/commands"), c => c.Key == command.Key);
    }

    [Fact]
    public async Task Roles_must_exist_and_an_update_without_them_keeps_the_restriction()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var bad = await ReadAsync<JsonObject>(
            await ConfigAdmin.PostAsync(Commands, new { key = Unique("bad"), typeKey = type, name = "Bad", patch = new { priority = 1 }, roles = UnknownRoles }), HttpStatusCode.BadRequest);
        Assert.True(bad["errors"]!.AsObject().ContainsKey("roles"));

        var command = await CreateCommandAsync(type, new { priority = 1 }, ["team_lead"]);
        var url = $"{Commands}/{command.Key}";
        async Task<WorkItemCommandDto> UpdateAsync(object body) =>
            await ReadAsync<WorkItemCommandDto>(await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, body, (await ConfigAdmin.GetAsync(url)).Headers.ETag!.ToString()));
        Assert.Equal(["team_lead"], (await UpdateAsync(new { typeKey = type, name = "Renamed", patch = new { priority = 1 } })).Roles);
        Assert.Empty((await UpdateAsync(new { typeKey = type, name = "Renamed", patch = new { priority = 1 }, roles = Array.Empty<string>() })).Roles);

        var log = await Root.GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=servicedesk.command&entityId={command.Id}");
        Assert.Contains(log["items"]![0]!["changes"]!.AsArray(), c => ((string?)c!["path"])!.StartsWith("roles", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_run_saves_the_edit_and_its_note_together_or_not_at_all()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreateItemAsync(type);
        var command = await CreateCommandAsync(type, new { priority = 1 }, note: "Escalated.");
        var plain = await CreateCommandAsync(type, new { priority = 2 });
        var invalid = await CreateCommandAsync(type, new { status = "no_such_status" }, note: "Never posted.");
        var noteOnly = await CreateCommandAsync(type, new { }, note: "Chased.", visibility: "Public");

        var ran = await RunAsync(DeskManager, item.Id, command.Key, " Escalated to the vendor. ");
        Assert.NotNull(ran.Headers.ETag);
        Assert.Equal(1, (await ReadAsync<WorkItemDto>(ran)).Priority);
        var notes = await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/work-items/{item.Id}/notes");
        Assert.Equal("Escalated to the vendor.", (string?)Assert.Single(notes["items"]!.AsArray())!["body"]);

        // Nothing left to change, but the note is still wanted.
        await ReadAsync<WorkItemDto>(await RunAsync(DeskManager, item.Id, command.Key, "Again."));
        Assert.Equal(2, await NoteCountAsync(DeskManager, item.Id));

        Assert.False((await RunAsync(DeskManager, item.Id, invalid.Key, "Never posted.")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RunAsync(DeskManager, item.Id, plain.Key, "Not offered.")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RunAsync(DeskManager, item.Id, noteOnly.Key)).StatusCode);
        Assert.Equal(2, await NoteCountAsync(DeskManager, item.Id));
        await ReadAsync<WorkItemDto>(await RunAsync(DeskManager, item.Id, noteOnly.Key, "Chased."));
        Assert.Equal(3, await NoteCountAsync(DeskManager, item.Id));

        var url = $"/api/v1/work-items/{item.Id}/commands/{plain.Key}";
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await DeskManager.PostAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await DeskManager.SendIfMatchAsync(HttpMethod.Post, url, new { }, "\"1\"")).StatusCode);
        var other = await CreateItemAsync("incident");
        Assert.Equal(HttpStatusCode.BadRequest, (await RunAsync(DeskManager, other.Id, plain.Key)).StatusCode);
    }

    [Fact]
    public async Task A_preview_counts_what_would_change_and_a_run_reports_each_item()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var command = await CreateCommandAsync(type, new { status = "resolved", priority = 1 }, note: "Sorted out.");
        var first = await CreateItemAsync(type, "First");
        var second = await CreateItemAsync(type, "Second");
        var notReady = await CreateItemAsync(type, "Not ready");
        var other = await CreateItemAsync("incident", "Another type");

        // Resolving needs a resolution, which one of the three doesn't have.
        var start = await CreateCommandAsync(type, new { status = "in_progress" });
        var ready = await CreateCommandAsync(type, new { resolutionCode = "user_guidance", resolutionNotes = "Explained." });
        Assert.Equal(3, (await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            $"{Commands}/{start.Key}/run", new { workItemIds = new[] { first.Id, second.Id, notReady.Id } }))).Applied);
        Assert.Equal(2, (await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            $"{Commands}/{ready.Key}/run", new { workItemIds = new[] { first.Id, second.Id } }))).Applied);
        var unknown = Guid.NewGuid();

        var preview = await ReadAsync<WorkItemCommandPreview>(await DeskManager.PostAsync(
            $"{Commands}/{command.Key}/preview", new { workItemIds = new[] { first.Id, second.Id, notReady.Id, other.Id, unknown, first.Id } }));
        Assert.Equal((5, 1, 1), (preview.Total, preview.OtherType, preview.NotAllowed));
        Assert.Equal([notReady.Id, second.Id, first.Id], preview.Items.Select(i => i.Id));

        // By search, with the list's own filter language.
        var filter = JsonNode.Parse($$"""{ "and": [{ "==": [{ "var": "typeKey" }, "{{type}}"] }, { "==": [{ "var": "title" }, "First"] }] }""")!.ToJsonString();
        var searched = await ReadAsync<WorkItemCommandPreview>(await DeskManager.PostAsync($"{Commands}/{command.Key}/preview", new { filter }));
        Assert.Equal((1, first.Number), (searched.Total, Assert.Single(searched.Items).Number));
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync($"{Commands}/{command.Key}/preview", new { filter = "{\"nope\":[]}" })).StatusCode);

        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            $"{Commands}/{command.Key}/run", new { workItemIds = new[] { notReady.Id, first.Id, unknown, second.Id, other.Id }, note = "Sorted out." }));
        Assert.Equal((2, 3), (run.Applied, run.Skipped));
        Assert.All(run.Items, i => Assert.Equal(i.Id == first.Id || i.Id == second.Id, i.Outcome == WorkItemCommandOutcome.Applied));
        Assert.All(run.Items.Where(i => i.Outcome == WorkItemCommandOutcome.Skipped), i => Assert.False(string.IsNullOrWhiteSpace(i.Reason)));
        Assert.Null(run.Items.Single(i => i.Id == unknown).Number);

        // A refused item's edit and note aren't carried into the next item's save.
        Assert.Equal((1, 1), (await NoteCountAsync(DeskManager, first.Id), await NoteCountAsync(DeskManager, second.Id)));
        Assert.Equal(0, await NoteCountAsync(DeskManager, notReady.Id));
        Assert.Equal(1, (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{second.Id}")).Priority);
        Assert.NotEqual(1, (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{notReady.Id}")).Priority);
    }

    [Fact]
    public async Task A_bulk_run_reaches_only_items_the_caller_may_change()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var command = await CreateCommandAsync(type, new { priority = 1 });
        var groupKey = Unique("grp");
        var group = await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key = groupKey, name = groupKey, externalId = groupKey }), HttpStatusCode.Created);
        var assign = await CreateCommandAsync(type, new { assignmentGroupId = group["id"]!.GetValue<Guid>() });
        var theirs = await CreateItemAsync(type, "In another team");
        await ReadAsync<WorkItemDto>(await RunAsync(DeskManager, theirs.Id, assign.Key));

        var preview = await ReadAsync<WorkItemCommandPreview>(await Agent.PostAsync($"{Commands}/{command.Key}/preview", new { workItemIds = new[] { theirs.Id } }));
        Assert.Equal((1, 0, 1), (preview.Total, preview.Items.Count, preview.NotAllowed));
        var run = await ReadAsync<WorkItemCommandRunResult>(await Agent.PostAsync($"{Commands}/{command.Key}/run", new { workItemIds = new[] { theirs.Id } }));
        Assert.Equal((0, 1), (run.Applied, run.Skipped));

        var member = new ApiClient(_http!, "run-member", $"itsm-agents,{groupKey}");
        Assert.Equal(1, (await ReadAsync<WorkItemCommandRunResult>(await member.PostAsync($"{Commands}/{command.Key}/run", new { workItemIds = new[] { theirs.Id } }))).Applied);
    }

    [Fact]
    public async Task Bulk_requests_are_limited()
    {
        _postgres.SkipIfUnavailable();
        var command = await CreateCommandAsync(await CreateTypeAsync(), new { priority = 1 });
        var tooMany = Enumerable.Range(0, 201).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var action in new[] { "preview", "run" })
        {
            var url = $"{Commands}/{command.Key}/{action}";
            Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync(url, new { workItemIds = tooMany })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync(url, new { workItemIds = Array.Empty<Guid>() })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync($"{Commands}/{command.Key}/preview", new { workItemIds = new[] { Guid.NewGuid() }, q = "x" })).StatusCode);
    }

    private const string BulkUpdate = "/api/v1/work-items/bulk-update";

    [Fact]
    public async Task A_bulk_update_sets_any_fields_on_what_a_search_matches_without_a_command()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "First");
        var second = await CreateItemAsync(type, "Second");
        var other = await CreateItemAsync("incident", "Another type");
        var filter = $$"""{"==":[{"var":"typeKey"},"{{type}}"]}""";

        var preview = await ReadAsync<WorkItemCommandPreview>(await DeskManager.PostAsync($"{BulkUpdate}/preview", new { typeKey = "incident", filter }));
        Assert.Equal([second.Id, first.Id], preview.Items.Select(i => i.Id));

        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(BulkUpdate, new
        {
            typeKey = type,
            workItemIds = new[] { first.Id, second.Id, other.Id },
            patch = new { priority = 1, title = "Mail outage", description = "Same cause." },
            note = " Merged into one. ",
        }));
        Assert.Equal((2, 1), (run.Applied, run.Skipped));
        var changed = await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{second.Id}");
        Assert.Equal((1, "Mail outage", "Same cause."), (changed.Priority, changed.Title, changed.Description));
        Assert.Equal(1, await NoteCountAsync(DeskManager, first.Id));
        Assert.Equal("Another type", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{other.Id}")).Title);
        Assert.DoesNotContain(await ConfigAdmin.GetJsonAsync<List<WorkItemCommandDto>>(Commands), c => c.Key == "bulk_update");

        // A note alone is an update too.
        Assert.Equal(1, (await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = new[] { first.Id }, note = "Again." }))).Applied);
    }

    [Fact]
    public async Task A_bulk_update_is_refused_like_an_edit_would_be()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreateItemAsync(type);
        var ids = new[] { item.Id };
        var patch = new { priority = 1 };
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = ids, patch })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.PostAsync($"{BulkUpdate}/preview", new { typeKey = type, workItemIds = ids })).StatusCode);

        // Being allowed to edit isn't enough.
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = ids, patch })).StatusCode);

        foreach (var bad in new object[]
        {
            new { typeKey = "server", workItemIds = ids, patch },
            new { typeKey = type, workItemIds = ids },
            new { typeKey = type, workItemIds = ids, patch = new { number = 7 } },
            new { typeKey = type, workItemIds = Array.Empty<Guid>(), patch },
            new { typeKey = type, workItemIds = Enumerable.Range(0, 201).Select(_ => Guid.NewGuid()).ToArray(), patch },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync(BulkUpdate, bad)).StatusCode);
        }

        // Values are checked against each item, which is skipped whole.
        var run = await ReadAsync<WorkItemCommandRunResult>(
            await DeskManager.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = ids, patch = new { title = "", priority = 1 }, note = "Not posted." }));
        Assert.Equal((0, 1), (run.Applied, run.Skipped));
        Assert.Equal(0, await NoteCountAsync(DeskManager, item.Id));
        Assert.Equal(item.Priority, (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Priority);
    }

    [Fact]
    public async Task A_bulk_update_takes_a_description_as_long_as_an_edit_does()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreateItemAsync(type);
        var description = new string('d', 32_000);
        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = new[] { item.Id }, patch = new { description } }));
        Assert.Equal(1, run.Applied);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync(BulkUpdate, new { typeKey = type, workItemIds = new[] { item.Id }, patch = new { description = new string('d', 64_001) } })).StatusCode);
    }

    [Fact]
    public async Task An_item_the_database_refuses_doesnt_hide_what_happened_to_the_others()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "First");
        var refused = await CreateItemAsync(type, "Refused by the database");
        var last = await CreateItemAsync(type, "Last");
        using (var scope = _factory!.Services.CreateScope())
        {
            // No update of this one item gets past the database.
            var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE servicedesk.work_items ADD CONSTRAINT ck_test_refused CHECK (title <> 'Refused by the database' OR priority <> 1)", Ct);
        }

        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            BulkUpdate, new { typeKey = type, workItemIds = new[] { first.Id, refused.Id, last.Id }, patch = new { priority = 1 }, note = "Once." }));
        Assert.Equal((2, 1), (run.Applied, run.Skipped));
        var skipped = Assert.Single(run.Items, i => i.Outcome == WorkItemCommandOutcome.Skipped);
        Assert.Equal((refused.Id, refused.Number), (skipped.Id, skipped.Number));
        Assert.Contains("try again", skipped.Reason, StringComparison.Ordinal);
        Assert.Equal((1, 0, 1), (await NoteCountAsync(DeskManager, first.Id), await NoteCountAsync(DeskManager, refused.Id), await NoteCountAsync(DeskManager, last.Id)));
    }

    [Fact]
    public async Task A_deadlock_on_one_item_doesnt_hide_what_happened_to_the_others()
    {
        _postgres.SkipIfUnavailable();
        Assert.SkipWhen(PostgresFixture.Provider == DatabaseProvider.SqlServer, "The trigger that stands in for a deadlock is PostgreSQL's.");
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "First");
        var unlucky = await CreateItemAsync(type, "Deadlocked");
        var last = await CreateItemAsync(type, "Last");
        using (var scope = _factory!.Services.CreateScope())
        {
            // EF Core wraps errors that may pass, unlike a broken constraint.
            await scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>().Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION servicedesk.test_deadlock() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'deadlock' USING ERRCODE = '40P01'; END $$;
                CREATE TRIGGER test_deadlock BEFORE UPDATE ON servicedesk.work_items FOR EACH ROW WHEN (OLD.title = 'Deadlocked') EXECUTE FUNCTION servicedesk.test_deadlock();
                """, Ct);
        }

        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            BulkUpdate, new { typeKey = type, workItemIds = new[] { first.Id, unlucky.Id, last.Id }, patch = new { priority = 1 }, note = "Once." }));
        Assert.Equal((2, 1), (run.Applied, run.Skipped));
        Assert.Equal(unlucky.Id, Assert.Single(run.Items, i => i.Outcome == WorkItemCommandOutcome.Skipped).Id);
        Assert.Equal((1, 0, 1), (await NoteCountAsync(DeskManager, first.Id), await NoteCountAsync(DeskManager, unlucky.Id), await NoteCountAsync(DeskManager, last.Id)));
    }

    [Fact]
    public async Task Text_the_database_cant_hold_is_a_bad_request_rather_than_a_run_of_skipped_items()
    {
        _postgres.SkipIfUnavailable();
        var item = await CreateItemAsync("incident");
        var response = await DeskManager.PostAsync(BulkUpdate, new { typeKey = "incident", workItemIds = new[] { item.Id }, patch = new { title = "a\0b" } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("NUL", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_patch_that_names_a_field_twice_changes_nothing()
    {
        _postgres.SkipIfUnavailable();
        var item = await CreateItemAsync("incident");
        const string patch = """{"priority":1,"priority":2}""";
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", patch, "\"1\"")).StatusCode);

        // An element is sent as it was written.
        using var body = JsonDocument.Parse($$"""{"typeKey":"incident","workItemIds":["{{item.Id}}"],"patch":{{patch}}}""");
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PostAsync(BulkUpdate, body.RootElement)).StatusCode);
        Assert.Equal(item.Priority, (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Priority);
    }

    private const string Runs = "/api/v1/work-items/bulk-runs";

    private static async Task<WorkItemCommandRunResult> UndoAsync(ApiClient by, Guid? runId) =>
        await ReadAsync<WorkItemCommandRunResult>(await by.PostAsync($"{Runs}/{runId}/undo", new { }));

    private async Task<WorkItemDto> GetItemAsync(Guid id) => await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{id}");

    [Fact]
    public async Task Undoing_puts_back_what_nobody_changed_since()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var untouched = await CreateItemAsync(type, "First");
        var partly = await CreateItemAsync(type, "Second");
        var wholly = await CreateItemAsync(type, "Third");
        var already = await CreateItemAsync(type, "Fourth");
        var ids = new[] { untouched.Id, partly.Id, wholly.Id, already.Id };

        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            "/api/v1/work-items/bulk-update", new { typeKey = type, workItemIds = ids, patch = new { title = "Same", priority = 1 }, note = "Set." }));
        Assert.Equal(4, run.Applied);
        Assert.NotNull(run.RunId);

        async Task EditAsync(Guid id, string patch) =>
            await ReadAsync<WorkItemDto>(await DeskManager.PatchAsync(
                $"/api/v1/work-items/{id}", patch, (await DeskManager.GetAsync($"/api/v1/work-items/{id}")).Headers.ETag!.Tag));
        await EditAsync(partly.Id, """{"priority":2}""");
        await EditAsync(wholly.Id, """{"priority":2,"title":"Other"}""");
        await EditAsync(already.Id, $$"""{"priority":{{already.Priority}},"title":"Fourth"}""");

        var undone = await UndoAsync(DeskManager, run.RunId);
        Assert.Equal((3, 1, null), (undone.Applied, undone.Skipped, undone.RunId));
        Assert.Equal("Changed again since, so left as it is: priority.", undone.Items.Single(i => i.Id == partly.Id).Reason);
        Assert.Equal(wholly.Id, Assert.Single(undone.Items, i => i.Outcome == WorkItemCommandOutcome.Skipped).Id);
        Assert.Equal(("First", untouched.Priority), (await GetItemAsync(untouched.Id)) is var a ? (a.Title, a.Priority) : default);
        Assert.Equal(("Second", 2), (await GetItemAsync(partly.Id)) is var b ? (b.Title, b.Priority) : default);
        Assert.Equal(("Other", 2), (await GetItemAsync(wholly.Id)) is var c ? (c.Title, c.Priority) : default);
        Assert.Equal(1, await NoteCountAsync(DeskManager, untouched.Id));

        // Only the one that was skipped is left to try again.
        var listed = Assert.Single(await DeskManager.GetJsonAsync<List<BulkRunDto>>(Runs), r => r.Id == run.RunId);
        Assert.Equal(("Bulk update", true, 4, 3), (listed.Name, listed.IsMine, listed.Changed, listed.Undone));
        Assert.Equal(wholly.Id, Assert.Single((await UndoAsync(DeskManager, run.RunId)).Items).Id);
        await EditAsync(wholly.Id, """{"priority":1,"title":"Same"}""");
        Assert.Equal(1, (await UndoAsync(DeskManager, run.RunId)).Applied);
        Assert.Equal("Third", (await GetItemAsync(wholly.Id)).Title);
        Assert.Empty((await UndoAsync(DeskManager, run.RunId)).Items);
    }

    [Fact]
    public async Task People_undo_their_own_runs_and_administrators_anyones()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreateItemAsync(type);
        var command = await CreateCommandAsync(type, new { priority = 1 });
        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync($"{Commands}/{command.Key}/run", new { workItemIds = new[] { item.Id } }));

        // The second time changes nothing, so there's nothing to undo.
        Assert.Null((await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync($"{Commands}/{command.Key}/run", new { workItemIds = new[] { item.Id } }))).RunId);

        var url = $"{Runs}/{run.RunId}/undo";
        var colleague = new ApiClient(_http!, Unique("desk"), "itsm-desk-managers");
        Assert.DoesNotContain(await colleague.GetJsonAsync<List<BulkRunDto>>(Runs), r => r.Id == run.RunId);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.PostAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.PostAsync($"{Runs}/{Guid.NewGuid()}/undo", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync(Runs)).StatusCode);

        var listed = Assert.Single(await Root.GetJsonAsync<List<BulkRunDto>>(Runs), r => r.Id == run.RunId);
        Assert.Equal(("Command", false), (listed.Name, listed.IsMine));
        Assert.NotNull(listed.StartedBy);
        Assert.Equal(1, (await UndoAsync(Root, run.RunId)).Applied);
        Assert.Equal(item.Priority, (await GetItemAsync(item.Id)).Priority);
    }

    [Fact]
    public async Task An_undo_the_lifecycle_refuses_is_skipped_and_changes_nothing()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreateItemAsync(type);
        var run = await ReadAsync<WorkItemCommandRunResult>(await DeskManager.PostAsync(
            "/api/v1/work-items/bulk-update", new { typeKey = type, workItemIds = new[] { item.Id }, patch = new { status = "in_progress", priority = 1 } }));
        var undone = Assert.Single((await UndoAsync(DeskManager, run.RunId)).Items);
        Assert.Equal(WorkItemCommandOutcome.Skipped, undone.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(undone.Reason));
        Assert.Equal(("in_progress", 1), (await GetItemAsync(item.Id)) is var now ? (now.Status, now.Priority) : default);
    }
}
