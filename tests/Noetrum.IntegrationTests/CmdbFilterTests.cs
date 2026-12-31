using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>The configuration item list's filter over core and custom fields, against real Postgres.</summary>
public sealed class CmdbFilterTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private static readonly string[] Sites = ["emea", "apac"];
    private static readonly string[] Emea = ["emea"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbFilterTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "filter-manager", "itsm-cmdb-managers");

    private ApiClient ConfigAdmin => new(_http!, "filter-config", "itsm-config-admins");

    private static async Task<JsonObject> CreatedAsync(ApiClient client, string path, object body)
    {
        var response = await client.PostAsync(path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!;
    }

    private async Task<string> CreateTypeAsync()
    {
        var key = $"cif_{Guid.NewGuid():N}"[..20];
        await CreatedAsync(ConfigAdmin, "/api/v1/types", new { key, name = "Filtered", parentKey = "server" });
        var fields = $"/api/v1/types/{key}/fields";
        await CreatedAsync(ConfigAdmin, fields, new { key = "slots", label = "Slots", type = "WholeNumber" });
        await CreatedAsync(ConfigAdmin, fields, new { key = "regions", label = "Regions", type = "MultiChoice", options = Sites });
        await CreatedAsync(ConfigAdmin, fields, new { key = "checked_on", label = "Checked on", type = "Date" });
        return key;
    }

    private static string Url(string filter, string extra = "") => $"{Items}?filter={Uri.EscapeDataString(filter)}{extra}";

    private async Task<IEnumerable<string>> NamesAsync(string type, string condition, string extra = "")
    {
        var page = await Manager.GetJsonAsync<ConfigurationItemPage>(Url($$"""{"and":[{"==":[{"var":"typeKey"},"{{type}}"]},{{condition}}]}""", extra));
        return page.Items.Select(i => i.Name).Order(StringComparer.Ordinal);
    }

    [Fact]
    public async Task Items_are_found_by_core_and_custom_fields_in_nested_groups()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var groupKey = $"cif-{Guid.NewGuid():N}"[..20];
        var group = (await CreatedAsync(Root, "/api/v1/groups", new { key = groupKey, name = groupKey }))["id"]!.GetValue<Guid>();
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "Alpha", description = "Rack 100%", ownerGroupId = group, ext = new { slots = 4, regions = Sites, checked_on = "2020-01-01" } });
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "beta", status = "Inactive", ext = new { slots = 16, regions = Emea } });
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "gamma", status = "Retired" });

        Assert.Equal(["Alpha"], await NamesAsync(type, """{"contains":[{"var":"name"},"ALPH"]}"""));
        Assert.Equal(["Alpha"], await NamesAsync(type, """{"contains":[{"var":"description"},"100%"]}"""));
        Assert.Equal(["beta", "gamma"], await NamesAsync(type, """{"in":[{"var":"status"},["Inactive","Retired"]]}"""));
        Assert.Equal(["Alpha"], await NamesAsync(type, $$"""{"==":[{"var":"ownerGroupId"},"{{group}}"]}"""));
        Assert.Equal(["beta", "gamma"], await NamesAsync(type, """{"==":[{"var":"ownerGroupId"},null]}"""));
        Assert.Equal(["beta"], await NamesAsync(type, """{">":[{"var":"ext.slots"},4]}"""));
        Assert.Equal(["Alpha"], await NamesAsync(type, """{"in":["apac",{"var":"ext.regions"}]}"""));
        Assert.Equal(["Alpha"], await NamesAsync(type, """{"<":[{"var":"ext.checked_on"},{"ago":[1,"days"]}]}"""));
        Assert.Equal(["Alpha", "beta", "gamma"], await NamesAsync(type, """{"==":[{"var":"lastSeenAt"},null]}"""));
        Assert.Equal(["Alpha", "gamma"], await NamesAsync(type, """{"or":[{"and":[{"==":[{"var":"status"},"Active"]},{"<=":[{"var":"ext.slots"},4]}]},{"==":[{"var":"ext.slots"},null]}]}"""));
    }

    [Fact]
    public async Task A_filter_narrows_the_other_conditions_and_every_page()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        for (var i = 0; i < 3; i++)
        {
            await CreatedAsync(Manager, Items, new { typeKey = type, name = $"node {i}", ext = new { slots = i } });
        }

        const string some = """{">":[{"var":"ext.slots"},0]}""";
        Assert.Equal(["node 1", "node 2"], await NamesAsync(type, some, "&q=node"));
        Assert.Empty(await NamesAsync(type, some, "&status=Retired"));

        var first = await Manager.GetJsonAsync<ConfigurationItemPage>(Url(some, $"&type={type}&limit=1"));
        var second = await Manager.GetJsonAsync<ConfigurationItemPage>(Url(some, $"&type={type}&limit=1&before={first.NextBefore}"));
        Assert.Equal(("node 2", "node 1"), (Assert.Single(first.Items).Name, Assert.Single(second.Items).Name));
        Assert.Null(second.NextBefore);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"nope":[]}""")]
    [InlineData("""{"==":[{"var":"statusBeforeMissing"},"Active"]}""")]
    [InlineData("""{"==":[{"var":"status"},"NoSuchStatus"]}""")]
    public async Task Bad_filters_are_refused(string filter)
    {
        _postgres.SkipIfUnavailable();
        var response = await Manager.GetAsync(Url(filter));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["errors"]!.AsObject().ContainsKey("filter"));
    }

    [Fact]
    public async Task Filtering_needs_cmdb_read()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "filter-nobody").GetAsync(Url("true"))).StatusCode);
    }

    [Fact]
    public async Task Search_text_can_hold_conditions_on_core_and_custom_fields()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var groupKey = $"cif-{Guid.NewGuid():N}"[..20];
        var group = (await CreatedAsync(Root, "/api/v1/groups", new { key = groupKey, name = $"Team {groupKey}" }))["id"]!.GetValue<Guid>();
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "mac one", ownerGroupId = group, ext = new { manufacturer = "Apple Inc.", slots = 4, regions = Sites, checked_on = "2020-01-01" } });
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "mac two", status = "Retired", ext = new { manufacturer = "apple", slots = 16, regions = Emea } });
        await CreatedAsync(Manager, Items, new { typeKey = type, name = "pc", ext = new { manufacturer = "Dell" } });

        async Task<IEnumerable<string>> FoundAsync(string q, string extra = "") =>
            (await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q={Uri.EscapeDataString($"type:{type} {q}")}{extra}")).Items.Select(i => i.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["mac one", "mac two"], await FoundAsync("Manufacturer:Apple"));
        Assert.Equal(["mac two"], await FoundAsync("manufacturer=apple"));
        Assert.Equal(["pc"], await FoundAsync("-manufacturer:apple"));
        Assert.Equal(["mac one", "mac two", "pc"], await FoundAsync("manufacturer:apple,dell"));
        Assert.Equal(["mac one"], await FoundAsync("manufacturer:apple -status:retired"));
        Assert.Equal(["mac two"], await FoundAsync("two manufacturer:apple"));
        Assert.Equal(["mac two"], await FoundAsync("slots>4"));
        Assert.Equal(["mac one"], await FoundAsync("regions:apac"));
        Assert.Equal(["mac one"], await FoundAsync("checked-on<2021-01-01"));
        Assert.Equal(["mac two", "pc"], await FoundAsync("ext.checked_on:none"));
        Assert.Equal(["mac one"], await FoundAsync($"group:\"team {groupKey}\""));
        Assert.Equal(["mac one"], await FoundAsync($"group:{groupKey}"));

        // Without words there's no best match, so the list is paged as usual.
        var first = await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q=type:{type}&limit=2");
        Assert.NotNull(first.NextBefore);
        Assert.Equal(["mac one"], await FoundAsync("", $"&before={first.NextBefore}"));

        // The same search decides what a bulk update would change.
        var preview = await Manager.PostAsync($"{Items}/bulk-update/preview", new { typeKey = "server", target = new { q = $"type:{type} manufacturer:apple" } });
        Assert.Equal(2, (int)(await preview.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["total"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.GetAsync($"{Items}?q=status:broken")).StatusCode);
    }
}
