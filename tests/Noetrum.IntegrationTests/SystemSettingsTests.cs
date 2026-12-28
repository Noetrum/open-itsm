using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Settings.Application;
using Noetrum.Persistence.Auditing;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Limits administrators change while the app runs: who may, what wins, and that the features follow at once.</summary>
public sealed class SystemSettingsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Settings = "/api/v1/settings";
    private const string Links = $"{Settings}/cmdb.max_links_per_work_item";
    private const string ExportRows = $"{Settings}/workitems.max_export_rows";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public SystemSettingsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithSetting("Cmdb:MaxLinksPerWorkItem", "2");
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "settings-desk", "itsm-desk-managers");

    private async Task<SystemSettingDto> SetAsync(string url, int value)
    {
        var current = await Root.GetJsonAsync<SystemSettingDto>(url);
        var response = await Root.SendIfMatchAsync(HttpMethod.Put, url, new { value }, current.Etag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SystemSettingDto>(ApiClient.Json, Ct))!;
    }

    private async Task ResetAsync(string url)
    {
        var current = await Root.GetJsonAsync<SystemSettingDto>(url);
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Delete, url, null, current.Etag)).StatusCode);
    }

    [Fact]
    public async Task Only_system_manage_reads_or_changes_settings()
    {
        _postgres.SkipIfUnavailable();
        foreach (var groups in new[] { null, "itsm-desk-managers", "itsm-cmdb-managers" })
        {
            var caller = new ApiClient(_http!, $"settings-{groups ?? "nobody"}", groups);
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.GetAsync(Settings)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.GetAsync(Links)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.SendIfMatchAsync(HttpMethod.Put, Links, new { value = 5 }, "\"0\"")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await caller.SendIfMatchAsync(HttpMethod.Delete, Links, null, "\"0\"")).StatusCode);
        }
    }

    [Fact]
    public async Task The_link_limit_follows_the_saved_value_then_server_configuration_again()
    {
        _postgres.SkipIfUnavailable();
        var created = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Outage", priority = 2 });
        var links = $"/api/v1/work-items/{(await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id}/configuration-items";
        var items = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            var item = await new ApiClient(_http!, "settings-cmdb", "itsm-cmdb-managers").PostAsync("/api/v1/cmdb/items", new { typeKey = "server", name = $"settings-{i}" });
            items.Add((await item.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id);
        }

        async Task<HttpStatusCode> LinkAsync(int index) => (await DeskManager.PutAsync($"{links}/{items[index]}")).StatusCode;

        Assert.Equal(HttpStatusCode.OK, await LinkAsync(0));
        Assert.Equal(HttpStatusCode.OK, await LinkAsync(1));
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync(2));

        var saved = await SetAsync(Links, 3);
        Assert.Equal((3, 2, true), (saved.Value, saved.DefaultValue, saved.IsCustomized));
        Assert.Equal(HttpStatusCode.OK, await LinkAsync(2));
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync(3));

        // Lowered below what the ticket has: nothing more fits, but every existing link still shows.
        await SetAsync(Links, 1);
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync(3));
        Assert.Equal(3, (await DeskManager.GetJsonAsync<List<ConfigurationItemSummaryDto>>(links)).Count);

        await ResetAsync(Links);
        var reset = await Root.GetJsonAsync<SystemSettingDto>(Links);
        Assert.Equal((2, false), (reset.Value, reset.IsCustomized));
    }

    [Fact]
    public async Task Lowering_the_relationship_limit_keeps_existing_ones_visible()
    {
        _postgres.SkipIfUnavailable();
        const string setting = $"{Settings}/cmdb.max_relationships_per_item";
        var manager = new ApiClient(_http!, "settings-cmdb", "itsm-cmdb-managers");
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            var item = await manager.PostAsync("/api/v1/cmdb/items", new { typeKey = "server", name = $"settings-rel-{i}" });
            ids.Add((await item.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id);
        }

        async Task<HttpStatusCode> RelateAsync(int target) =>
            (await manager.PostAsync($"/api/v1/cmdb/items/{ids[0]}/relationships", new { kind = "DependsOn", targetId = ids[target] })).StatusCode;

        Assert.Equal(HttpStatusCode.Created, await RelateAsync(1));
        Assert.Equal(HttpStatusCode.Created, await RelateAsync(2));
        await SetAsync(setting, 1);
        Assert.Equal(HttpStatusCode.Conflict, await RelateAsync(3));
        Assert.Equal(2, (await manager.GetJsonAsync<List<RelationshipDto>>($"/api/v1/cmdb/items/{ids[0]}/relationships")).Count);
        await ResetAsync(setting);
        Assert.Equal(HttpStatusCode.Created, await RelateAsync(3));
    }

    [Fact]
    public async Task The_bulk_command_limit_follows_the_saved_value()
    {
        _postgres.SkipIfUnavailable();
        const string setting = $"{Settings}/workitems.max_command_items";
        var key = $"cmd_{Guid.NewGuid():N}"[..20];
        var command = await Root.PostAsync("/api/v1/commands", new { key, name = "Raise", typeKey = "incident", patch = new { priority = 1 } });
        Assert.Equal(HttpStatusCode.Created, command.StatusCode);
        var two = new[] { Guid.NewGuid(), Guid.NewGuid() };
        Task<HttpResponseMessage> RunAsync() => DeskManager.PostAsync($"/api/v1/commands/{key}/run", new { workItemIds = two });

        Assert.Equal(HttpStatusCode.OK, (await RunAsync()).StatusCode);
        await SetAsync(setting, 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await RunAsync()).StatusCode);
        await ResetAsync(setting);
    }

    [Fact]
    public async Task The_export_limit_follows_the_saved_value()
    {
        _postgres.SkipIfUnavailable();
        var tag = Guid.NewGuid().ToString("N")[..10];
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = $"Export {tag}", priority = 3 })).StatusCode);
        }

        var export = $"/api/v1/work-items/export?q={tag}";
        await SetAsync(ExportRows, 1);
        var refused = await DeskManager.GetAsync(export);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("More than 1 work items match", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await SetAsync(ExportRows, 2);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.GetAsync(export)).StatusCode);

        await ResetAsync(ExportRows);
        Assert.Equal(5000, (await Root.GetJsonAsync<SystemSettingDto>(ExportRows)).Value);
    }

    [Fact]
    public async Task Writes_need_the_current_version_a_known_key_and_a_value_in_range()
    {
        _postgres.SkipIfUnavailable();

        // Tests in a class run one at a time, and the others reset what they save.
        var unsaved = await Root.GetJsonAsync<SystemSettingDto>(ExportRows);
        Assert.False(unsaved.IsCustomized);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Root.PutAsync(ExportRows, new { value = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Root.DeleteAsync(ExportRows)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync($"{Settings}/no.such_setting")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.SendIfMatchAsync(HttpMethod.Put, $"{Settings}/no.such_setting", new { value = 1 }, "\"0\"")).StatusCode);
        foreach (var value in new[] { 0, -1, 25_001 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Root.SendIfMatchAsync(HttpMethod.Put, ExportRows, new { value }, unsaved.Etag)).StatusCode);
        }

        var saved = await SetAsync(ExportRows, 10);
        Assert.NotEqual(unsaved.Etag, saved.Etag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Root.SendIfMatchAsync(HttpMethod.Put, ExportRows, new { value = 20 }, unsaved.Etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Root.SendIfMatchAsync(HttpMethod.Delete, ExportRows, null, unsaved.Etag)).StatusCode);
        Assert.Equal(10, (await Root.GetJsonAsync<SystemSettingDto>(ExportRows)).Value);
        await ResetAsync(ExportRows);
    }

    [Fact]
    public async Task Changes_and_resets_are_audited_with_who_made_them()
    {
        _postgres.SkipIfUnavailable();
        await SetAsync(ExportRows, 300);
        await SetAsync(ExportRows, 400);
        await ResetAsync(ExportRows);

        var page = await Root.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=settings.setting&entityId=workitems.max_export_rows&limit=3");

        Assert.All(page.Items, e => Assert.Equal(IntegrationFactory.RootSubject, e.ActorId));
        var update = Assert.Single(page.Items, e => e.Action == AuditAction.Updated);
        var change = Assert.Single(update.Changes);
        Assert.Equal(("value", 300, 400), (change.Path, change.Old!.GetValue<int>(), change.New!.GetValue<int>()));
        Assert.Single(page.Items, e => e.Action == AuditAction.Created);
        Assert.Single(page.Items, e => e.Action == AuditAction.Deleted);
    }
}
