using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Commands for configuration items: defining them, and running them on one item or many.</summary>
public sealed class CmdbCommandsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string Commands = "/api/v1/cmdb/commands";
    private const string Mine = "/api/v1/me/cmdb-commands";
    private static readonly string[] SettingsAdmin = ["settings_admin"];
    private static readonly string[] UnknownRoles = ["no_such_role"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbCommandsTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "cicmd-manager", "itsm-cmdb-managers");

    private ApiClient ConfigAdmin => new(_http!, "cicmd-config", "itsm-config-admins");

    /// <summary>Can read configuration items, but not change them.</summary>
    private ApiClient Agent => new(_http!, "cicmd-agent", "itsm-agents");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    /// <summary>A kind of server with two extension fields of its own.</summary>
    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("cicmd");
        await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Rack server", parentKey = "server" }), HttpStatusCode.Created);
        await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "rack", label = "Rack", type = "Text" }), HttpStatusCode.Created);
        await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "slot", label = "Slot", type = "WholeNumber" }), HttpStatusCode.Created);
        return type;
    }

    private async Task<string> CreateCommandAsync(string type, object patch, string[]? roles = null) =>
        (await ReadAsync<CiCommandDto>(await ConfigAdmin.PostAsync(Commands, new { key = Unique("cmd"), typeKey = type, name = "Command", patch, roles }), HttpStatusCode.Created)).Key;

    private async Task<ConfigurationItemDto> CreateItemAsync(string type, string name, object? ext = null) =>
        await ReadAsync<ConfigurationItemDto>(await Manager.PostAsync(Items, new { typeKey = type, name, description = "As it was.", ext }), HttpStatusCode.Created);

    /// <summary>Someone whose only role holds just this permission.</summary>
    private async Task<ApiClient> HolderOfAsync(string permission)
    {
        var holder = new ApiClient(_http!, Unique("holder"));
        var role = Unique("only");
        await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/roles", new { key = role, name = role, grants = new[] { new { permission } } }), HttpStatusCode.Created);
        await RoleSetup.AssignAsync(Root, holder, role);
        return holder;
    }

    private async Task<ConfigurationItemDto> GetItemAsync(Guid id) => await Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{id}");

    private static async Task<HttpResponseMessage> RunAsync(ApiClient by, Guid id, string key) =>
        await by.SendIfMatchAsync(HttpMethod.Post, $"{Items}/{id}/commands/{key}", new { }, (await by.GetAsync($"{Items}/{id}")).Headers.ETag!.ToString());

    private static async Task<CiCommandRunResult> RunOnManyAsync(ApiClient by, string key, params Guid[] itemIds) =>
        await ReadAsync<CiCommandRunResult>(await by.PostAsync($"{Commands}/{key}/run", new { itemIds }));

    private static async Task<CiCommandPreview> PreviewAsync(ApiClient by, string key, object request) =>
        await ReadAsync<CiCommandPreview>(await by.PostAsync($"{Commands}/{key}/preview", request));

    private async Task<ApiClient> RegisterClientAsync()
    {
        var clientId = Unique("sync");
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "cmdb.read", "cmdb.manage");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    [Fact]
    public async Task Configuration_admins_define_commands_and_mistakes_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("cmd");
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.PostAsync(Commands, new { key, typeKey = "server", name = "No", patch = new { status = "Retired" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Manager.GetAsync(Commands)).StatusCode);

        async Task RefusedAsync(string field, object request)
        {
            var problem = await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync(Commands, request), HttpStatusCode.BadRequest);
            Assert.True(problem["errors"]!.AsObject().ContainsKey(field), problem.ToJsonString());
        }

        var retire = new { status = "Retired" };
        await RefusedAsync("typeKey", new { key, typeKey = "incident", name = "X", patch = retire });
        await RefusedAsync("key", new { key = "Bad Key", typeKey = "server", name = "X", patch = retire });
        await RefusedAsync("roles", new { key, typeKey = "server", name = "X", patch = retire, roles = UnknownRoles });
        foreach (var patch in new object[] { new { }, new { name = "Renamed" }, new { status = "Gone" }, new { status = 2 }, new { status = (string?)null }, new { ownerGroupId = Guid.NewGuid() }, new { ownerGroupId = "x" }, new { ext = 1 } })
        {
            await RefusedAsync("patch", new { key, typeKey = "server", name = "X", patch });
        }

        var created = await ConfigAdmin.PostAsync(Commands, new { key, typeKey = "server", name = " Retire ", patch = retire, roles = SettingsAdmin });
        Assert.Equal("Retire", (await ReadAsync<CiCommandDto>(created, HttpStatusCode.Created)).Name);
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.PostAsync(Commands, new { key, typeKey = "server", name = "Again", patch = retire })).StatusCode);

        // An update that says nothing about roles can't open the command to everyone.
        var url = $"{Commands}/{key}";
        var update = new { typeKey = "computer", name = "Renamed", patch = retire };
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await ConfigAdmin.PutAsync(url, update)).StatusCode);
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, created.Headers.ETag!.ToString());
        Assert.Equal(("computer", "settings_admin"), ((await ReadAsync<CiCommandDto>(updated)).TypeKey, (await ConfigAdmin.GetJsonAsync<CiCommandDto>(url)).Roles.Single()));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, created.Headers.ETag!.ToString())).StatusCode);

        var id = (await ConfigAdmin.GetJsonAsync<CiCommandDto>(url)).Id;
        var log = await Root.GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=cmdb.command&entityId={id}");
        Assert.Equal(2, log["items"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, new { }, updated.Headers.ETag!.ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Running_needs_cmdb_manage_and_the_commands_roles()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var open = await CreateCommandAsync("server", new { status = "Inactive" });
        var limited = await CreateCommandAsync(type, new { status = "Retired" }, SettingsAdmin);
        var item = await CreateItemAsync(type, "web");
        var one = new { itemIds = new[] { item.Id } };

        var mine = (await Manager.GetJsonAsync<List<CiCommandDto>>($"{Mine}?type={type}")).Select(c => c.Key).ToList();
        Assert.Contains(open, mine);
        Assert.DoesNotContain(limited, mine);
        Assert.DoesNotContain(open, (await Manager.GetJsonAsync<List<CiCommandDto>>($"{Mine}?type=application")).Select(c => c.Key));
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.GetAsync($"{Mine}?type=incident")).StatusCode);

        // The same answer as for a command that doesn't exist, on every way to run it.
        Assert.Equal(HttpStatusCode.NotFound, (await RunAsync(Manager, item.Id, limited)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PostAsync($"{Commands}/{limited}/preview", one)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PostAsync($"{Commands}/{limited}/run", one)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Agent.GetAsync($"{Items}/{item.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RunAsync(Agent, item.Id, open)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync($"{Commands}/{open}/preview", one)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync($"{Commands}/{open}/run", one)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync(Mine)).StatusCode);
        Assert.Equal(CiStatus.Active, (await GetItemAsync(item.Id)).Status);

        var holder = new ApiClient(_http!, Unique("holder"), "itsm-cmdb-managers");
        await RoleSetup.AssignAsync(Root, holder, "settings_admin");
        Assert.Equal(CiStatus.Retired, (await ReadAsync<ConfigurationItemDto>(await RunAsync(holder, item.Id, limited))).Status);
    }

    [Fact]
    public async Task A_run_changes_only_what_the_command_sets()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var groupKey = Unique("grp");
        var group = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key = groupKey, name = groupKey }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var item = await CreateItemAsync(type, "web", new { rack = "A1", slot = 3 });
        var move = await CreateCommandAsync(type, new { ownerGroupId = group, ext = new { rack = "B2" } });
        var clear = await CreateCommandAsync(type, new { ownerGroupId = (Guid?)null, ext = new { rack = (string?)null } });

        var ran = await RunAsync(Manager, item.Id, move);
        Assert.NotNull(ran.Headers.ETag);
        var moved = await ReadAsync<ConfigurationItemDto>(ran);
        Assert.Equal(("web", "As it was.", CiStatus.Active, group), (moved.Name, moved.Description, moved.Status, moved.OwnerGroup!.Id));
        Assert.Equal(("B2", 3), ((string?)moved.Ext["rack"], (int?)moved.Ext["slot"]));

        var cleared = await ReadAsync<ConfigurationItemDto>(await RunAsync(Manager, item.Id, clear));
        Assert.Null(cleared.OwnerGroup);
        Assert.Equal("slot", Assert.Single(cleared.Ext).Key);

        var url = $"{Items}/{item.Id}/commands/{move}";
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PostAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Post, url, new { }, "\"1\"")).StatusCode);
        var other = await CreateItemAsync("server", "another type");
        Assert.Equal(HttpStatusCode.BadRequest, (await RunAsync(Manager, other.Id, move)).StatusCode);
    }

    [Fact]
    public async Task A_bulk_run_reports_each_item_and_a_refused_one_holds_nothing_back()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();

        // Offered on every server, but only this type has the field, so plain servers refuse it.
        var command = await CreateCommandAsync("server", new { status = "Inactive", ext = new { rack = "C3" } });
        var plain = await CreateItemAsync("server", "plain");
        var first = await CreateItemAsync(type, "first");
        var second = await CreateItemAsync(type, "second");
        var application = await CreateItemAsync("application", "app");
        var unknown = Guid.NewGuid();

        var preview = await PreviewAsync(Manager, command, new { itemIds = new[] { plain.Id, first.Id, second.Id, application.Id, unknown, first.Id } });
        Assert.Equal((5, 1, 1), (preview.Total, preview.OtherType, preview.NotAllowed));
        Assert.Equal([second.Id, first.Id, plain.Id], preview.Items.Select(i => i.Id));
        Assert.Equal(CiStatus.Active, (await GetItemAsync(first.Id)).Status);

        var run = await RunOnManyAsync(Manager, command, plain.Id, first.Id, unknown, application.Id, second.Id, first.Id);
        Assert.Equal((2, 3), (run.Applied, run.Skipped));
        Assert.All(run.Items, i => Assert.Equal(i.Id == first.Id || i.Id == second.Id, i.Outcome == CiCommandOutcome.Applied));
        Assert.All(run.Items.Where(i => i.Outcome == CiCommandOutcome.Skipped), i => Assert.False(string.IsNullOrWhiteSpace(i.Reason)));
        Assert.Null(run.Items.Single(i => i.Id == unknown).Name);

        // The refused item's half-made edit wasn't saved with the next one.
        Assert.Equal(CiStatus.Active, (await GetItemAsync(plain.Id)).Status);
        Assert.Equal((CiStatus.Inactive, "C3"), ((await GetItemAsync(second.Id)).Status, (string?)(await GetItemAsync(second.Id)).Ext["rack"]));

        // Each change is audited as the person's own; running it again changes nothing.
        Assert.Equal(2, (await RunOnManyAsync(Manager, command, first.Id, second.Id)).Applied);
        var log = await Root.GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=cmdb.item&entityId={first.Id}");
        Assert.Equal(2, log["items"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_preview_takes_the_lists_own_conditions()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var command = await CreateCommandAsync(type, new { status = "Retired" });
        var low = await CreateItemAsync(type, "node low", new { slot = 1 });
        var high = await CreateItemAsync(type, "node high", new { slot = 9 });
        await RunOnManyAsync(Manager, await CreateCommandAsync(type, new { status = "Inactive" }), high.Id);

        async Task<IEnumerable<Guid>> ChosenAsync(object request) => (await PreviewAsync(Manager, command, request)).Items.Select(i => i.Id);
        Assert.Equal([high.Id, low.Id], await ChosenAsync(new { type }));
        Assert.Equal([low.Id], await ChosenAsync(new { type, status = "Active" }));
        Assert.Equal([high.Id], await ChosenAsync(new { type, q = "high" }));
        Assert.Equal([high.Id], await ChosenAsync(new { type, filter = """{">":[{"var":"ext.slot"},5]}""" }));
        Assert.Empty(await ChosenAsync(new { type, expiring = true }));
        Assert.Empty(await ChosenAsync(new { type, seenBefore = DateTimeOffset.UtcNow }));

        var url = $"{Commands}/{command}/preview";
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(url, new { filter = """{"nope":[]}""" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(url, new { itemIds = new[] { low.Id }, type })).StatusCode);
    }

    [Fact]
    public async Task Integrations_cant_reach_another_integrations_items_with_a_command()
    {
        _postgres.SkipIfUnavailable();
        var (ownerClient, otherClient) = (await RegisterClientAsync(), await RegisterClientAsync());
        var command = await CreateCommandAsync("server", new { status = "Inactive" });
        var synced = await ReadAsync<ConfigurationItemDto>(await ownerClient.PutAsync($"{Items}/external/{Unique("ext")}", new { typeKey = "server", name = "synced" }), HttpStatusCode.Created);

        var refused = await PreviewAsync(otherClient, command, new { itemIds = new[] { synced.Id } });
        Assert.Equal((0, 1), (refused.Items.Count, refused.NotAllowed));
        Assert.Equal((0, 1), ((await RunOnManyAsync(otherClient, command, synced.Id)).Applied, (await RunOnManyAsync(otherClient, command, synced.Id)).Skipped));
        Assert.Equal(HttpStatusCode.Forbidden, (await RunAsync(otherClient, synced.Id, command)).StatusCode);
        Assert.Equal(CiStatus.Active, (await GetItemAsync(synced.Id)).Status);

        // People may, and are told that a sync can undo it.
        Assert.True(Assert.Single((await PreviewAsync(Manager, command, new { itemIds = new[] { synced.Id } })).Items).IsSynced);
        Assert.Equal(1, (await RunOnManyAsync(Manager, command, synced.Id)).Applied);
    }

    [Fact]
    public async Task Bulk_runs_are_capped_by_the_system_setting()
    {
        _postgres.SkipIfUnavailable();
        const string setting = "/api/v1/settings/cmdb.max_command_items";
        var type = await CreateTypeAsync();
        var command = await CreateCommandAsync(type, new { status = "Inactive" });
        var items = new[] { (await CreateItemAsync(type, "one")).Id, (await CreateItemAsync(type, "two")).Id };
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync($"{Commands}/{command}/run", new { itemIds = Array.Empty<Guid>() })).StatusCode);

        async Task<string> EtagAsync() => (await Root.GetAsync(setting)).Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, setting, new { value = 1 }, await EtagAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync($"{Commands}/{command}/run", new { itemIds = items })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync($"{Commands}/{command}/preview", new { itemIds = items })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync($"{Commands}/{command}/preview", new { type })).StatusCode);

        Assert.True((await Root.SendIfMatchAsync(HttpMethod.Delete, setting, new { }, await EtagAsync())).IsSuccessStatusCode);
        Assert.Equal(2, (await RunOnManyAsync(Manager, command, items)).Applied);
    }

    [Fact]
    public async Task A_deadlock_on_one_item_doesnt_hide_what_happened_to_the_others()
    {
        _postgres.SkipIfUnavailable();
        Assert.SkipWhen(PostgresFixture.Provider == DatabaseProvider.SqlServer, "The trigger that stands in for a deadlock is PostgreSQL's.");
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "first");
        var unlucky = await CreateItemAsync(type, "deadlocked");
        var last = await CreateItemAsync(type, "last");
        using (var scope = _factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CmdbDbContext>();
            var table = db.Model.FindEntityType(typeof(ConfigurationItem))!.GetSchemaQualifiedTableName()!;
            var sql = """
                CREATE FUNCTION public.test_ci_deadlock() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'deadlock' USING ERRCODE = '40P01'; END $$;
                CREATE TRIGGER test_ci_deadlock BEFORE UPDATE ON TABLE_NAME FOR EACH ROW WHEN (OLD.name = 'deadlocked') EXECUTE FUNCTION public.test_ci_deadlock();
                """.Replace("TABLE_NAME", table, StringComparison.Ordinal);
            await db.Database.ExecuteSqlRawAsync(sql, Ct);
        }

        var run = await ReadAsync<CiCommandRunResult>(await Manager.PostAsync(
            $"{Items}/bulk-update", new { typeKey = type, itemIds = new[] { first.Id, unlucky.Id, last.Id }, patch = new { description = "Moved." } }));
        Assert.Equal((2, 1), (run.Applied, run.Skipped));
        Assert.Equal(unlucky.Id, Assert.Single(run.Items, i => i.Outcome == CiCommandOutcome.Skipped).Id);
        Assert.Equal("Moved.", (await GetItemAsync(last.Id)).Description);
    }

    [Fact]
    public async Task A_bulk_update_sets_any_fields_on_what_a_search_matches_without_a_command()
    {
        _postgres.SkipIfUnavailable();
        const string url = $"{Items}/bulk-update";
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "first", new { rack = "A1", slot = 3 });
        var second = await CreateItemAsync(type, "second");
        var plain = await CreateItemAsync("server", "plain");

        var preview = await ReadAsync<CiCommandPreview>(await Manager.PostAsync($"{url}/preview", new { typeKey = "server", target = new { type } }));
        Assert.Equal([second.Id, first.Id], preview.Items.Select(i => i.Id));

        var patch = new { description = "Moved.", status = "Inactive", ext = new { rack = "B2" } };
        var run = await ReadAsync<CiCommandRunResult>(await Manager.PostAsync(url, new { typeKey = "server", itemIds = new[] { first.Id, second.Id, plain.Id }, patch }));
        Assert.Equal((2, 1), (run.Applied, run.Skipped));
        var changed = await GetItemAsync(first.Id);
        Assert.Equal(("first", "Moved.", CiStatus.Inactive, "B2", 3), (changed.Name, changed.Description, changed.Status, (string?)changed.Ext["rack"], (int?)changed.Ext["slot"]));
        Assert.Equal("As it was.", (await GetItemAsync(plain.Id)).Description);

        await ReadAsync<CiCommandRunResult>(await Manager.PostAsync(url, new { typeKey = type, itemIds = new[] { first.Id }, patch = new { name = "renamed", description = (string?)null } }));
        changed = await GetItemAsync(first.Id);
        Assert.Equal(("renamed", null, "B2"), (changed.Name, changed.Description, (string?)changed.Ext["rack"]));

        var ids = new[] { first.Id };
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(url, new { typeKey = type, itemIds = ids, patch })).StatusCode);

        // The bulk update permission alone doesn't let anyone edit, and editing alone doesn't let them do it in bulk.
        foreach (var permission in new[] { "cmdb.manage", "cmdb.bulk_update" })
        {
            var half = await HolderOfAsync(permission);
            Assert.Equal(HttpStatusCode.Forbidden, (await half.PostAsync(url, new { typeKey = type, itemIds = ids, patch })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await half.PostAsync($"{url}/preview", new { typeKey = type, target = new { itemIds = ids } })).StatusCode);
        }

        foreach (var bad in new object[]
        {
            new { typeKey = "incident", itemIds = ids, patch },
            new { typeKey = type, itemIds = ids, patch = new { } },
            new { typeKey = type, itemIds = ids, patch = new { name = (string?)null } },
            new { typeKey = type, itemIds = ids, patch = new { externalId = "x" } },
            new { typeKey = type, itemIds = Array.Empty<Guid>(), patch },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(url, bad)).StatusCode);
        }
    }

    [Fact]
    public async Task A_bulk_update_can_be_undone_field_by_field()
    {
        _postgres.SkipIfUnavailable();
        const string runs = $"{Items}/bulk-runs";
        var type = await CreateTypeAsync();
        var first = await CreateItemAsync(type, "first", new { rack = "A1", slot = 3 });
        var second = await CreateItemAsync(type, "second");
        var run = await ReadAsync<CiCommandRunResult>(await Manager.PostAsync($"{Items}/bulk-update", new
        {
            typeKey = type,
            itemIds = new[] { first.Id, second.Id },
            patch = new { name = "same", description = (string?)null, status = "Retired", ext = new { rack = "B2", slot = 7 } },
        }));
        Assert.Equal(2, run.Applied);
        var moved = await CreateCommandAsync(type, new { ext = new { rack = "C3" } });
        await ReadAsync<ConfigurationItemDto>(await RunAsync(Manager, second.Id, moved));

        var url = $"{runs}/{run.RunId}/undo";
        var colleague = new ApiClient(_http!, Unique("manager"), "itsm-cmdb-managers");
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.PostAsync(url, new { })).StatusCode);
        Assert.DoesNotContain(await colleague.GetJsonAsync<List<BulkRunDto>>(runs), r => r.Id == run.RunId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(url, new { })).StatusCode);
        Assert.Contains(await Root.GetJsonAsync<List<BulkRunDto>>(runs), r => r.Id == run.RunId && !r.IsMine);

        var undone = await ReadAsync<CiCommandRunResult>(await Manager.PostAsync(url, new { }));
        Assert.Equal((2, 0), (undone.Applied, undone.Skipped));
        Assert.Equal("Changed again since, so left as it is: rack.", undone.Items.Single(i => i.Id == second.Id).Reason);
        var back = await GetItemAsync(first.Id);
        Assert.Equal(("first", "As it was.", CiStatus.Active, "A1", 3), (back.Name, back.Description, back.Status, (string?)back.Ext["rack"], (int?)back.Ext["slot"]));
        back = await GetItemAsync(second.Id);
        Assert.Equal(("second", "As it was.", CiStatus.Active, "C3"), (back.Name, back.Description, back.Status, (string?)back.Ext["rack"]));
        Assert.False(back.Ext.ContainsKey("slot"));
        Assert.Equal((2, 2), Assert.Single(await Manager.GetJsonAsync<List<BulkRunDto>>(runs), r => r.Id == run.RunId) is var r ? (r.Changed, r.Undone) : default);
    }
}
