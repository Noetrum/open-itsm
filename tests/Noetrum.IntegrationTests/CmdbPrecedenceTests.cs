using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Several integrations sharing one item: who may join, whose values win, and what missing and unlinked mean then.</summary>
public sealed class CmdbPrecedenceTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string Order = "/api/v1/cmdb/source-precedence";
    private static readonly string[][] BySerial = [["serial"]];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbPrecedenceTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "prec-manager", "itsm-cmdb-managers");

    private ApiClient ConfigAdmin => new(_http!, "prec-config", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "prec-agent", "itsm-agents");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private sealed record Source(ApiClient Api, string ClientId)
    {
        public string Key => $"client:{ClientId}";
    }

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    private async Task<Source> RegisterAsync()
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, ["cmdb.read", "cmdb.manage"]);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new Source(new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}"), clientId);
    }

    /// <summary>A computer subtype identified by serial number, with two more fields.</summary>
    private async Task<string> TypeAsync()
    {
        var type = Unique("laptop");
        await OkAsync(await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Laptop", parentKey = "computer" }), HttpStatusCode.Created);
        foreach (var key in new[] { "serial", "grade", "site" })
        {
            await OkAsync(await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key, label = key, type = "Text" }), HttpStatusCode.Created);
        }

        await OkAsync(await Manager.PutAsync($"/api/v1/cmdb/identification-rules/{type}", new { rules = BySerial }), HttpStatusCode.OK);
        return type;
    }

    private static async Task OkAsync(HttpResponseMessage response, HttpStatusCode expected) =>
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");

    private static async Task<ConfigurationItemDto> ItemAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        await OkAsync(response, expected);
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!;
    }

    private async Task DeclareAsync(string type, params string[] sources)
    {
        var etag = (await Manager.GetAsync($"{Order}/{type}")).Headers.ETag?.Tag;
        await OkAsync(etag is null
            ? await Manager.PutAsync($"{Order}/{type}", new { sources })
            : await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Order}/{type}", new { sources }, etag), HttpStatusCode.OK);
    }

    private static Task<HttpResponseMessage> SyncAsync(Source source, string externalId, object item) => source.Api.PutAsync($"{Items}/external/{externalId}", item);

    private static async Task<CiBatchUpsertResult> MergeAsync(Source source, string externalId, object item)
    {
        var response = await source.Api.PostAsync($"{Items}/external", new { mode = "Merge", items = new[] { new { externalId, item } } });
        await OkAsync(response, HttpStatusCode.OK);
        return Assert.Single((await response.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items);
    }

    private Task<ConfigurationItemDto> GetAsync(Guid id) => Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{id}");

    private async Task<string> EtagAsync(Guid id) => (await Manager.GetAsync($"{Items}/{id}")).Headers.ETag!.Tag;

    private async Task<HttpResponseMessage> EditAsync(ApiClient editor, Guid id, object body) =>
        await editor.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{id}", body, await EtagAsync(id));

    private static async Task<ReportMissingItemsResponse> MissingAsync(Source source, string externalId, string? status = "Inactive")
    {
        var response = await source.Api.PostAsync($"{Items}/external/missing", new { externalIds = new[] { externalId }, status });
        await OkAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ReportMissingItemsResponse>(ApiClient.Json, Ct))!;
    }

    private static string? Ext(ConfigurationItemDto item, string key) => (string?)item.Ext[key];

    /// <summary>An item two integrations share, <c>High</c> before <c>Low</c>; High sent name and serial, Low joined with a grade.</summary>
    private async Task<(string Type, Source High, Source Low, Guid Id, string Serial)> SharedAsync()
    {
        var type = await TypeAsync();
        var (high, low) = (await RegisterAsync(), await RegisterAsync());
        await DeclareAsync(type, high.Key, low.Key);
        var serial = Unique("sn");
        var made = await ItemAsync(await SyncAsync(high, "h1", new { typeKey = type, name = "high", ext = new { serial } }), HttpStatusCode.Created);
        var joined = await MergeAsync(low, "l1", new { typeKey = type, name = "low", ext = new { serial, grade = "low-grade" } });
        Assert.Equal((CiBatchUpsertOutcome.Matched, made.Id), (joined.Outcome, joined.ItemId!.Value));
        return (type, high, low, made.Id, serial);
    }

    [Fact]
    public async Task People_declare_an_order_that_derived_types_inherit()
    {
        _postgres.SkipIfUnavailable();
        var type = await TypeAsync();
        var derived = Unique("dev_laptop");
        await OkAsync(await ConfigAdmin.PostAsync("/api/v1/types", new { key = derived, name = "Developer laptop", parentKey = type }), HttpStatusCode.Created);
        var source = await RegisterAsync();
        var body = new { sources = new[] { source.Key, "people" } };

        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PutAsync($"{Order}/{type}", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await source.Api.PutAsync($"{Order}/{type}", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PutAsync($"{Order}/incident", body)).StatusCode);
        await OkAsync(await Manager.PutAsync($"{Order}/{type}", body), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PutAsync($"{Order}/{type}", body)).StatusCode);

        var inherited = await Agent.GetJsonAsync<SourcePrecedenceDto>($"{Order}/{derived}");
        Assert.Equal((type, 2), (inherited.DeclaredOn, inherited.Sources.Count));
        Assert.Null((await Agent.GetAsync($"{Order}/{derived}")).Headers.ETag);

        // An empty list of its own turns the inherited order off.
        await DeclareAsync(derived);
        Assert.Empty((await Agent.GetJsonAsync<SourcePrecedenceDto>($"{Order}/{derived}")).Sources);
        var etag = (await Manager.GetAsync($"{Order}/{derived}")).Headers.ETag!.Tag;
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Order}/{derived}", null, "\"1\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Order}/{derived}", null, etag)).StatusCode);
        Assert.Equal(type, (await Agent.GetJsonAsync<SourcePrecedenceDto>($"{Order}/{derived}")).DeclaredOn);
    }

    [Theory]
    [InlineData("intune")]
    [InlineData("client:")]
    [InlineData("client:a b")]
    [InlineData("People")]
    [InlineData(null)]
    public void Orders_name_people_or_a_client(string? source) => Assert.NotNull(CmdbService.ReadOrder([source]).Error);

    [Fact]
    public void Orders_are_short_distinct_and_spell_ids_as_callers_do()
    {
        var id = Guid.NewGuid();
        Assert.Equal([$"client:{id:D}", "people"], CmdbService.ReadOrder([$"client:{id.ToString("D").ToUpperInvariant()}", "people"]).Sources!);
        Assert.NotNull(CmdbService.ReadOrder([$"client:{id:D}", $"client:{id:N}"]).Error);
        Assert.NotNull(CmdbService.ReadOrder([.. Enumerable.Range(0, 11).Select(i => $"client:{i}")]).Error);
        Assert.NotNull(CmdbService.ReadOrder(null).Error);
    }

    [Fact]
    public async Task Only_integrations_the_order_names_share_an_item()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, serial) = await SharedAsync();
        var third = await RegisterAsync();
        var body = new { typeKey = type, name = "third", ext = new { serial } };
        Assert.Equal(HttpStatusCode.Conflict, (await SyncAsync(third, "t1", body)).StatusCode);

        // Naming it isn't enough while one that already syncs the item isn't named.
        await DeclareAsync(type, high.Key, third.Key);
        Assert.Equal(HttpStatusCode.Conflict, (await SyncAsync(third, "t1", body)).StatusCode);
        await DeclareAsync(type, high.Key, low.Key, third.Key);
        Assert.Equal(id, (await ItemAsync(await SyncAsync(third, "t1", body))).Id);

        // A second id of an integration that already syncs the item is another thing with the same serial number.
        Assert.Equal(HttpStatusCode.Conflict, (await SyncAsync(low, "l2", body)).StatusCode);
        var item = await GetAsync(id);
        Assert.Equal([high.ClientId, low.ClientId, third.ClientId], item.Sources.Select(s => s.Source));
        Assert.Equal((high.ClientId, "h1"), (item.ExternalSource, item.ExternalId));
        var known = await Agent.GetJsonAsync<List<string>>("/api/v1/cmdb/sources");
        Assert.Contains(high.ClientId, known);
        Assert.Contains(low.ClientId, known);
    }

    [Fact]
    public async Task The_higher_source_wins_and_the_lower_fills_the_gaps()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, serial) = await SharedAsync();
        var item = await GetAsync(id);
        Assert.Equal(("high", "low-grade"), (item.Name, Ext(item, "grade")));
        Assert.Equal((high.Key, low.Key), (item.FieldSources["name"], item.FieldSources["ext.grade"]));

        // A repeat changes nothing, so the two don't take turns.
        await MergeAsync(low, "l1", new { typeKey = type, name = "low", ext = new { serial, grade = "low-grade" } });
        Assert.Equal(item.UpdatedAt, (await GetAsync(id)).UpdatedAt);

        // The higher source takes a field over once it sends it, and leaves alone what it merges around.
        await MergeAsync(high, "h1", new { typeKey = type, name = "high" });
        Assert.Equal(low.Key, (await GetAsync(id)).FieldSources["ext.grade"]);
        await MergeAsync(high, "h1", new { typeKey = type, ext = new { grade = "high-grade" } });
        await MergeAsync(low, "l1", new { typeKey = type, ext = new { grade = "low-grade" } });
        Assert.Equal("high-grade", Ext(await GetAsync(id), "grade"));

        // Clearing its own value lets the lower one fill it again.
        await MergeAsync(high, "h1", new { typeKey = type, ext = new Dictionary<string, string?> { ["grade"] = null } });
        await MergeAsync(low, "l1", new { typeKey = type, ext = new { grade = "low-grade" } });
        Assert.Equal("low-grade", Ext(await GetAsync(id), "grade"));
    }

    [Fact]
    public async Task Replacing_clears_only_the_senders_own_fields()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, serial) = await SharedAsync();
        await ItemAsync(await SyncAsync(high, "h1", new { typeKey = type, name = "high", description = "from high", ext = new { serial } }));
        var item = await GetAsync(id);
        Assert.Equal(("from high", "low-grade"), (item.Description, Ext(item, "grade")));

        item = await ItemAsync(await SyncAsync(low, "l1", new { typeKey = type, name = "low" }));
        Assert.Equal(("high", "from high", serial, null), (item.Name, item.Description, Ext(item, "serial"), Ext(item, "grade")));
    }

    [Fact]
    public async Task Peoples_edits_hold_only_where_the_order_puts_them()
    {
        _postgres.SkipIfUnavailable();
        var type = await TypeAsync();
        var source = await RegisterAsync();
        var synced = new { typeKey = type, name = "synced", ext = new { serial = Unique("sn"), site = "synced" } };
        var id = (await ItemAsync(await SyncAsync(source, "s1", synced), HttpStatusCode.Created)).Id;
        object Edited(string? site) => new { name = "synced", ext = new { serial = synced.ext.serial, site } };

        // Without an order, and with people last, a sync overwrites them.
        await ItemAsync(await EditAsync(Manager, id, Edited("typed")));
        Assert.Equal("people", (await GetAsync(id)).FieldSources["ext.site"]);
        Assert.Equal("synced", Ext(await ItemAsync(await SyncAsync(source, "s1", synced)), "site"));
        await DeclareAsync(type, source.Key, "people");
        await ItemAsync(await EditAsync(Manager, id, Edited("typed")));
        Assert.Equal("synced", Ext(await ItemAsync(await SyncAsync(source, "s1", synced)), "site"));

        // With people first their value stays, until they clear it. What they didn't touch is still the sync's.
        await DeclareAsync(type, "people", source.Key);
        await ItemAsync(await EditAsync(Manager, id, Edited("typed")));
        var kept = await ItemAsync(await SyncAsync(source, "s1", new { typeKey = type, name = "renamed", ext = synced.ext }));
        Assert.Equal(("renamed", "typed"), (kept.Name, Ext(kept, "site")));
        await ItemAsync(await EditAsync(Manager, id, new { name = "renamed", ext = new { serial = synced.ext.serial } }));
        Assert.Equal("synced", Ext(await ItemAsync(await SyncAsync(source, "s1", synced)), "site"));
    }

    [Fact]
    public async Task A_new_order_applies_from_the_next_sync()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, _) = await SharedAsync();
        await DeclareAsync(type, low.Key, high.Key);
        Assert.Equal("high", (await GetAsync(id)).Name);
        await MergeAsync(low, "l1", new { typeKey = type, name = "low" });
        await MergeAsync(high, "h1", new { typeKey = type, name = "high" });
        Assert.Equal("low", (await GetAsync(id)).Name);

        // Without an order the first linked comes first, and both keep syncing.
        await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Order}/{type}", null, (await Manager.GetAsync($"{Order}/{type}")).Headers.ETag!.Tag);
        await MergeAsync(high, "h1", new { typeKey = type, name = "high" });
        await MergeAsync(low, "l1", new { typeKey = type, name = "low" });
        Assert.Equal("high", (await GetAsync(id)).Name);
    }

    [Fact]
    public async Task An_item_is_missing_once_no_integration_has_it()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, _) = await SharedAsync();
        Assert.Equal(1, (await MissingAsync(high, "h1")).Marked);
        var item = await GetAsync(id);
        Assert.Equal((CiStatus.Active, null), (item.Status, item.MissingSince));

        // Each integration sees its own state, so the one that reported it doesn't report it again.
        Assert.NotNull(Assert.Single((await high.Api.GetJsonAsync<SyncedItemPage>($"{Items}/external")).Items).MissingSince);
        var lows = Assert.Single((await low.Api.GetJsonAsync<SyncedItemPage>($"{Items}/external")).Items);
        Assert.Equal(("l1", null), (lows.ExternalId, lows.MissingSince));

        // The lower one may now correct what the higher one can't keep current.
        await MergeAsync(low, "l1", new { typeKey = type, name = "low" });
        Assert.Equal("low", (await GetAsync(id)).Name);

        Assert.Equal(1, (await MissingAsync(low, "l1")).Marked);
        Assert.Equal(1, (await MissingAsync(low, "l1")).AlreadyMissing);
        item = await GetAsync(id);
        Assert.Equal(CiStatus.Inactive, item.Status);
        Assert.NotNull(item.MissingSince);

        // Any of them having it again gives the status back.
        await MergeAsync(low, "l1", new { typeKey = type, name = "low" });
        item = await GetAsync(id);
        Assert.Equal((CiStatus.Active, null), (item.Status, item.MissingSince));
        await MergeAsync(high, "h1", new { typeKey = type, name = "high" });
        Assert.Equal("high", (await GetAsync(id)).Name);
    }

    [Fact]
    public async Task A_missing_item_gets_the_status_the_highest_integration_asked_for()
    {
        _postgres.SkipIfUnavailable();
        var (_, high, low, id, _) = await SharedAsync();
        await MissingAsync(high, "h1", "Retired");
        await MissingAsync(low, "l1");
        Assert.Equal(CiStatus.Retired, (await GetAsync(id)).Status);

        // One that asks for nothing doesn't cancel what the other asked for.
        (_, high, low, id, _) = await SharedAsync();
        await MissingAsync(high, "h1", "Retired");
        await MissingAsync(low, "l1", null);
        Assert.Equal(CiStatus.Retired, (await GetAsync(id)).Status);
    }

    [Fact]
    public async Task Unlinking_the_last_integration_that_has_an_item_makes_it_missing()
    {
        _postgres.SkipIfUnavailable();
        var (_, high, low, id, _) = await SharedAsync();
        await MissingAsync(high, "h1");
        Assert.Equal(CiStatus.Active, (await GetAsync(id)).Status);
        var left = await ItemAsync(await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Items}/{id}/external?source={low.ClientId}", null, await EtagAsync(id)));
        Assert.Equal(CiStatus.Inactive, left.Status);
        Assert.NotNull(left.MissingSince);
    }

    [Fact]
    public async Task Integrations_finding_the_same_new_device_at_once_share_one_item()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, _, _) = await SharedAsync();
        for (var round = 0; round < 5; round++)
        {
            var body = new { typeKey = type, name = "new", ext = new { serial = Unique("sn") } };
            var items = await Task.WhenAll(new[] { high, low }.Select(async s => await (await SyncAsync(s, $"new-{round}", body)).Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct)));
            Assert.Equal(items[0]!.Id, items[1]!.Id);
        }
    }

    [Fact]
    public async Task Integrations_reporting_an_item_at_the_same_time_see_each_others_reports()
    {
        _postgres.SkipIfUnavailable();
        for (var round = 0; round < 3; round++)
        {
            var (_, high, low, id, _) = await SharedAsync();
            await Task.WhenAll(MissingAsync(high, "h1"), MissingAsync(low, "l1"));
            Assert.Equal(CiStatus.Inactive, (await GetAsync(id)).Status);
        }
    }

    [Fact]
    public async Task A_direct_edit_cant_get_around_the_order()
    {
        _postgres.SkipIfUnavailable();
        var (_, _, low, id, serial) = await SharedAsync();
        var refused = await EditAsync(low.Api, id, new { name = "low", ext = new { serial, grade = "low-grade" } });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("name", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await EditAsync(low.Api, id, new { name = "high", ext = new { grade = "low-grade" } })).StatusCode);
        Assert.Equal("changed", Ext(await ItemAsync(await EditAsync(low.Api, id, new { name = "high", ext = new { serial, grade = "changed" } })), "grade"));
        Assert.Equal("changed", Ext(await ItemAsync(await low.Api.GetAsync($"{Items}/external/l1")), "grade"));

        var stranger = await RegisterAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await EditAsync(stranger.Api, id, new { name = "stolen" })).StatusCode);
    }

    [Fact]
    public async Task Unlinking_names_the_integration_when_several_share_the_item()
    {
        _postgres.SkipIfUnavailable();
        var (type, high, low, id, serial) = await SharedAsync();
        async Task<HttpResponseMessage> Unlink(string query) => await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Items}/{id}/external{query}", null, await EtagAsync(id));

        Assert.Equal(HttpStatusCode.Conflict, (await Unlink("")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Unlink("?source=nobody")).StatusCode);
        var before = await EtagAsync(id);
        var left = await ItemAsync(await Unlink($"?source={low.ClientId}"));
        Assert.Equal(high.ClientId, Assert.Single(left.Sources).Source);
        Assert.NotEqual(before, await EtagAsync(id));

        // It joins again, and takes the first place when the first one goes; values of the one that left are free to replace.
        await MergeAsync(low, "l1", new { typeKey = type, ext = new { serial } });
        left = await ItemAsync(await Unlink($"?source={high.ClientId}"));
        Assert.Equal((low.ClientId, "l1"), (left.ExternalSource, left.ExternalId));
        await MergeAsync(low, "l1", new { typeKey = type, name = "low" });
        Assert.Equal("low", (await GetAsync(id)).Name);
        Assert.Empty((await ItemAsync(await Unlink(""))).Sources);
    }

    [Fact]
    public async Task Joining_at_the_same_time_links_once()
    {
        _postgres.SkipIfUnavailable();
        var (type, _, low, id, serial) = await SharedAsync();
        await ItemAsync(await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Items}/{id}/external?source={low.ClientId}", null, await EtagAsync(id)));
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SyncAsync(low, "l1", new { typeKey = type, name = "low", ext = new { serial } })));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(2, (await GetAsync(id)).Sources.Count);
    }

    [Fact]
    public async Task Items_from_before_get_their_link_and_field_owners()
    {
        _postgres.SkipIfUnavailable();
        Assert.SkipWhen(PostgresFixture.Provider == DatabaseProvider.SqlServer, "There are no items from before on SQL Server.");
        var type = await TypeAsync();
        var source = await RegisterAsync();
        var synced = await ItemAsync(await SyncAsync(source, "old", new { typeKey = type, name = "old", status = "Active", ext = new { serial = Unique("sn") } }), HttpStatusCode.Created);
        var manual = await ItemAsync(await Manager.PostAsync(Items, new { typeKey = type, name = "typed", description = "by hand", status = "Active" }), HttpStatusCode.Created);
        using (var scope = _factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CmdbDbContext>();
            await db.Database.ExecuteSqlAsync($"DELETE FROM cmdb.item_sources WHERE item_id = {synced.Id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE cmdb.configuration_items SET field_sources = '{{}}' WHERE id IN ({synced.Id}, {manual.Id})", Ct);
            await db.Database.ExecuteSqlRawAsync(SourcePrecedenceBackfill.Links, Ct);

            // Raw SQL is a format string to EF, so its braces are doubled.
            await db.Database.ExecuteSqlRawAsync(SourcePrecedenceBackfill.FieldSources.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal), Ct);
        }

        var after = await GetAsync(synced.Id);
        Assert.Equal(after.LastSeenAt, Assert.Single(after.Sources).LastSeenAt);
        Assert.Equal(synced.FieldSources.OrderBy(p => p.Key, StringComparer.Ordinal), after.FieldSources.OrderBy(p => p.Key, StringComparer.Ordinal));
        Assert.Equal(manual.FieldSources.OrderBy(p => p.Key, StringComparer.Ordinal), (await GetAsync(manual.Id)).FieldSources.OrderBy(p => p.Key, StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await SyncAsync(source, "old", new { typeKey = type, name = "new" })).StatusCode);
    }
}
