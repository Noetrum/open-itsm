using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>The work item list's filter over custom fields and long text, against real Postgres.</summary>
public sealed class AdvancedFilterTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private static readonly string[] Regions = ["emea", "apac", "amer"];
    private static readonly string[] EmeaAndApac = ["emea", "apac"];
    private static readonly string[] Amer = ["amer"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public AdvancedFilterTests(PostgresFixture postgres)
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

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient ConfigAdmin => new(_http!, "carl", "itsm-config-admins");

    private async Task<string> CreateTypeAsync()
    {
        var key = $"flt_{Guid.NewGuid():N}"[..20];
        await CreatedAsync(ConfigAdmin, "/api/v1/types", new { key, name = "Filtered", parentKey = "incident" });
        var fields = $"/api/v1/types/{key}/fields";
        await CreatedAsync(ConfigAdmin, fields, new { key = "site", label = "Site", type = "Text" });
        await CreatedAsync(ConfigAdmin, fields, new { key = "seats", label = "Seats", type = "WholeNumber" });
        await CreatedAsync(ConfigAdmin, fields, new { key = "vip", label = "VIP", type = "Boolean" });
        await CreatedAsync(ConfigAdmin, fields, new { key = "regions", label = "Regions", type = "MultiChoice", options = Regions });
        await CreatedAsync(ConfigAdmin, fields, new { key = "visit_on", label = "Visit on", type = "Date" });
        await CreatedAsync(ConfigAdmin, fields, new { key = "seen_at", label = "Seen at", type = "DateTime" });
        return key;
    }

    private static async Task<JsonObject> CreatedAsync(ApiClient client, string path, object body)
    {
        var response = await client.PostAsync(path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
    }

    private async Task<string> MatchesAsync(string type, string filter)
    {
        var response = await DeskManager.GetAsync($"{WorkItems}?typeKey={type}&filter={Uri.EscapeDataString(filter)}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{filter}: {await response.Content.ReadAsStringAsync(Ct)}");
        var page = (await response.Content.ReadFromJsonAsync<WorkItemPage>(ApiClient.Json, Ct))!;
        return string.Concat(page.Items.Select(i => i.Title[0]).Order());
    }

    [Fact]
    public async Task Custom_fields_and_long_text_can_be_filtered_by_every_operator()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await CreatedAsync(DeskManager, WorkItems, new
        {
            typeKey = type,
            title = "A",
            description = "The VPN drops.\nTwice a day, 100% of the time.",
            ext = new { site = "Berlin (HQ)", seats = 5, vip = true, regions = EmeaAndApac, visit_on = "2026-03-01", seen_at = "2026-03-01T01:00:00+02:00" },
        });
        await CreatedAsync(DeskManager, WorkItems, new
        {
            typeKey = type,
            title = "B",
            description = "Printer",
            ext = new { site = "berlin", seats = 40, vip = false, regions = Amer, visit_on = "2026-04-01", seen_at = "2026-03-01T00:30:00.000Z" },
        });
        await CreatedAsync(DeskManager, WorkItems, new { typeKey = type, title = "C" });

        (string Filter, string Expected)[] cases =
        [
            ("""{"contains":[{"var":"description"},"vpn"]}""", "A"),
            ("""{"contains":[{"var":"description"},"100%"]}""", "A"),
            ("""{"contains":[{"var":"description"},"1_0"]}""", ""),
            ("""{"==":[{"var":"description"},null]}""", "C"),
            ("""{"contains":[{"var":"ext.site"},"BERLIN"]}""", "AB"),
            ("""{"contains":[{"var":"ext.site"},"(hq)"]}""", "A"),
            ("""{"contains":[{"var":"ext.site"},"b.rlin"]}""", ""),
            ("""{"contains":[{"var":"ext.site"},"\" || true || \""]}""", ""),
            ("""{"in":["Berlin",{"var":"ext.site"}]}""", "A"),
            ("""{"==":[{"var":"ext.site"},"berlin"]}""", "B"),
            ("""{"!=":[{"var":"ext.site"},"berlin"]}""", "AC"),
            ("""{"in":[{"var":"ext.site"},["berlin","Paris"]]}""", "B"),
            ("""{"in":[{"var":"ext.site"},["berlin",null]]}""", "BC"),
            ("""{"in":[{"var":"ext.site"},[]]}""", ""),
            ("""{"==":[{"var":"ext.site"},null]}""", "C"),
            ("""{"!=":[{"var":"ext.site"},null]}""", "AB"),
            ("""{">":[{"var":"ext.seats"},9]}""", "B"),
            ("""{"<=":[1,{"var":"ext.seats"},5]}""", "A"),
            ("""{"<":[{"var":"ext.seats"},"9"]}""", ""),
            ("""{"==":[{"var":"ext.vip"},true]}""", "A"),
            ("""{"==":[{"var":"ext.vip"},false]}""", "B"),
            ("""{"var":"ext.vip"}""", "A"),
            ("""{"!":{"var":"ext.vip"}}""", "BC"),
            ("""{"in":["apac",{"var":"ext.regions"}]}""", "A"),
            ("""{"in":["apa",{"var":"ext.regions"}]}""", ""),
            ("""{"!":{"in":["apac",{"var":"ext.regions"}]}}""", "BC"),
            ("""{"<":[{"var":"ext.visit_on"},"2026-03-15"]}""", "A"),
            ("""{"<":[{"var":"ext.visit_on"},{"fromNow":[1000,"weeks"]}]}""", "AB"),
            ("""{"<":[{"var":"ext.seen_at"},"2026-03-01T00:00:00Z"]}""", "A"),
            ("""{"==":[{"var":"ext.seen_at"},"2026-02-28T23:00:00Z"]}""", "A"),
            // Text that isn't a time doesn't fail the query.
            ("""{"<":[{"var":"ext.site"},"2026-03-01T00:00:00Z"]}""", ""),
            ("""{"==":[{"var":"ext.no_such_field"},"x"]}""", ""),
            ("""{"or":[{"and":[{"==":[{"var":"ext.vip"},false]},{"in":[{"var":"status"},["new","closed"]]}]},{"==":[{"var":"ext.seats"},5]}]}""", "AB"),
        ];
        foreach (var (filter, expected) in cases)
        {
            Assert.Equal((filter, expected), (filter, await MatchesAsync(type, filter)));
        }
    }

    [Theory]
    [InlineData("""{"contains":[{"var":"priority"},"1"]}""")]
    [InlineData("""{"contains":[{"var":"title"},"\u0000"]}""")]
    [InlineData("""{"==":[{"var":"ext.site"},"\u0000"]}""")]
    [InlineData("""{"==":[{"var":"ext.a\" || true"},"x"]}""")]
    [InlineData("""{"==":[{"var":"ext.site"},{"var":"ext.seats"}]}""")]
    [InlineData("""{">":[{"var":"ext.vip"},true]}""")]
    [InlineData("""{"in":[{"var":"ext.site"},[["x"]]]}""")]
    [InlineData("""{"==":[{"var":"priority"},1],"==":[{"var":"priority"},2]}""")]
    [InlineData("""{"!":{"==":[{"var":"priority"},1],"==":[{"var":"priority"},2]}}""")]
    public async Task Filters_that_make_no_sense_are_refused(string filter)
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{WorkItems}?filter={Uri.EscapeDataString(filter)}")).StatusCode);
    }

    [Fact]
    public async Task Number_and_export_use_the_same_filter()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var item = await CreatedAsync(DeskManager, WorkItems, new { typeKey = type, title = "Numbered", ext = new { site = "Oslo" } });
        var number = long.Parse(item["number"]!.GetValue<string>().TrimStart('I', 'N', 'C'), System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal("N", await MatchesAsync(type, $$"""{"==":[{"var":"number"},{{number}}]}"""));
        var export = await DeskManager.GetAsync($"{WorkItems}/export?typeKey={type}&filter={Uri.EscapeDataString("""{"contains":[{"var":"ext.site"},"osl"]}""")}");
        Assert.Contains("Numbered", await export.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
