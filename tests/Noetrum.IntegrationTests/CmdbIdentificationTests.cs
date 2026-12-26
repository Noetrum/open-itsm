using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class CmdbIdentificationTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string Rules = "/api/v1/cmdb/identification-rules";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CmdbIdentificationTests(PostgresFixture postgres)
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

    private ApiClient Manager => new(_http!, "ident-manager", "itsm-cmdb-managers");

    private ApiClient ConfigAdmin => new(_http!, "ident-config", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "ident-agent", "itsm-agents");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    /// <summary>A rules body: each argument is one rule's fields, comma-separated.</summary>
    private static object Body(params string[] rules) => new { rules = rules.Select(r => r.Split(',')).ToArray() };

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    private async Task<ApiClient> RegisterAsync()
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, ["cmdb.read", "cmdb.manage"]);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");
    }

    /// <summary>A computer subtype with serial and MAC fields, and a type derived from it.</summary>
    private async Task<(string Type, string Derived)> TypesAsync()
    {
        var type = Unique("laptop");
        var derived = Unique("dev_laptop");
        async Task Created(string url, object body)
        {
            var response = await ConfigAdmin.PostAsync(url, body);
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        }

        await Created("/api/v1/types", new { key = type, name = "Laptop", parentKey = "computer" });
        await Created($"/api/v1/types/{type}/fields", new { key = "serial", label = "Serial number", type = "Text" });
        await Created($"/api/v1/types/{type}/fields", new { key = "mac", label = "MAC address", type = "Text" });
        await Created($"/api/v1/types/{type}/fields", new { key = "managed", label = "Managed", type = "Boolean" });
        await Created("/api/v1/types", new { key = derived, name = "Developer laptop", parentKey = type });
        return (type, derived);
    }

    private async Task<Guid> ManualAsync(string type, string name, object ext)
    {
        var response = await Manager.PostAsync(Items, new { typeKey = type, name, ext });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!.Id;
    }

    private static async Task<ConfigurationItemDto> ItemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Cmdb_managers_declare_identification_rules_that_derived_types_inherit()
    {
        _postgres.SkipIfUnavailable();
        var (type, derived) = await TypesAsync();
        var url = $"{Rules}/{type}";

        var none = await Manager.GetJsonAsync<IdentificationRulesDto>(url);
        Assert.Null(none.DeclaredOn);
        Assert.Empty(none.Rules);

        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PutAsync(url, Body("serial"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync(url, Body("owner"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync(url, Body("managed"))).StatusCode);

        // Syncs hold cmdb.manage, but rules decide what a sync may take over, so integrations can't set them.
        var integration = await RegisterAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await integration.PutAsync(url, Body("serial"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync(url, Body("serial,serial"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync(url, Body("mac,name", "name,mac"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync(url, Body("serial", "mac", "name", "serial,mac", "serial,name", "mac,name"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PutAsync($"{Rules}/incident", Body("name"))).StatusCode);

        var set = await Manager.PutAsync(url, Body("serial", "mac,name"));
        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync(Ct));
        var etag = set.Headers.ETag!.Tag;
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PutAsync(url, Body())).StatusCode);

        var inherited = await Manager.GetAsync($"{Rules}/{derived}");
        Assert.Null(inherited.Headers.ETag);
        var rules = (await inherited.Content.ReadFromJsonAsync<IdentificationRulesDto>(ApiClient.Json, Ct))!;
        Assert.Equal(type, rules.DeclaredOn);
        Assert.Equal(["serial", "mac,name"], rules.Rules.Select(r => string.Join(',', r)));
        Assert.Contains(await Manager.GetJsonAsync<List<IdentificationRulesDto>>(Rules), r => r.TypeKey == type);

        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await integration.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);
        Assert.Null((await Manager.GetJsonAsync<IdentificationRulesDto>($"{Rules}/{derived}")).DeclaredOn);
    }

    [Fact]
    public async Task Syncs_link_unlinked_items_their_rules_identify_and_never_take_another_integrations()
    {
        _postgres.SkipIfUnavailable();
        var (type, _) = await TypesAsync();
        Assert.Equal(HttpStatusCode.OK, (await Manager.PutAsync($"{Rules}/{type}", Body("serial", "mac,name"))).StatusCode);
        var serial = Unique("SN");
        var twin = Unique("SN");
        var mac = Unique("mac");
        var bySerial = await ManualAsync(type, "lap-a", new { serial });
        var byMac = await ManualAsync(type, "lap-b", new { mac });
        await ManualAsync(type, "lap-c", new { serial = twin });
        await ManualAsync(type, "lap-d", new { serial = twin });
        var discovery = await RegisterAsync();

        // Matched by serial: the hand-made item is linked and replaced by what the sync sent, not duplicated.
        var linked = await ItemAsync(await discovery.PutAsync($"{Items}/external/a-{serial}", new { typeKey = type, name = "lap-a.corp", ext = new { serial } }), HttpStatusCode.OK);
        Assert.Equal(bySerial, linked.Id);
        Assert.Equal("lap-a.corp", linked.Name);
        Assert.Equal($"a-{serial}", linked.ExternalId);
        Assert.NotNull(linked.LastSeenAt);
        Assert.Equal(bySerial, (await ItemAsync(await discovery.GetAsync($"{Items}/external/a-{serial}"), HttpStatusCode.OK)).Id);

        // The second rule needs both fields; the serial is absent, so the first is skipped.
        var batch = await discovery.PostAsync($"{Items}/external", new
        {
            items = new object[]
            {
                new { externalId = $"b-{mac}", item = new { typeKey = type, name = "lap-b", ext = new { mac } } },
                new { externalId = $"e-{mac}", item = new { typeKey = type, name = "lap-e", ext = new { mac } } },
                new { externalId = $"c-{twin}", item = new { typeKey = type, name = "lap-c", ext = new { serial = twin } } },
                new { externalId = $"a2-{serial}", item = new { typeKey = type, name = "lap-a", ext = new { serial } } },
            },
        });
        Assert.True(batch.StatusCode == HttpStatusCode.OK, await batch.Content.ReadAsStringAsync(Ct));
        var results = (await batch.Content.ReadFromJsonAsync<CiBatchUpsertResponse>(ApiClient.Json, Ct))!.Items;
        Assert.Equal([CiBatchUpsertOutcome.Matched, CiBatchUpsertOutcome.Created, CiBatchUpsertOutcome.Failed, CiBatchUpsertOutcome.Failed], results.Select(r => r.Outcome));
        Assert.Equal(byMac, results[0].ItemId);
        Assert.Contains("more than one", results[2].Errors![string.Empty][0], StringComparison.Ordinal);
        Assert.Contains($"a-{serial}", results[3].Errors![string.Empty][0], StringComparison.Ordinal);

        // Another integration can't claim (or learn the id of) an item this one syncs.
        var other = await RegisterAsync();
        var refused = await other.PutAsync($"{Items}/external/x-{serial}", new { typeKey = type, name = "stolen", ext = new { serial } });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.DoesNotContain($"a-{serial}", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("lap-a.corp", (await Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{bySerial}")).Name);

        // A wrong link is undone by people, never by an integration; the item stays.
        var current = await Manager.GetAsync($"{Items}/{bySerial}");
        var unlink = $"{Items}/{bySerial}/external";
        Assert.Equal(HttpStatusCode.Forbidden, (await discovery.SendIfMatchAsync(HttpMethod.Delete, unlink, null, current.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.DeleteAsync(unlink)).StatusCode);
        var unlinked = await ItemAsync(await Manager.SendIfMatchAsync(HttpMethod.Delete, unlink, null, current.Headers.ETag!.Tag), HttpStatusCode.OK);
        Assert.Equal((null, null, (DateTimeOffset?)null), (unlinked.ExternalSource, unlinked.ExternalId, unlinked.LastSeenAt));
        Assert.Equal(HttpStatusCode.NotFound, (await discovery.GetAsync($"{Items}/external/a-{serial}")).StatusCode);

        // Without rules, a sync creates its own item as before.
        var rules = await Manager.GetAsync($"{Rules}/{type}");
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Rules}/{type}", null, rules.Headers.ETag!.Tag)).StatusCode);
        var fresh = await ItemAsync(await other.PutAsync($"{Items}/external/x-{serial}", new { typeKey = type, name = "lap-a copy", ext = new { serial } }), HttpStatusCode.Created);
        Assert.NotEqual(bySerial, fresh.Id);
    }

    [Fact]
    public async Task Rules_compare_what_the_types_rules_make_of_the_sent_fields()
    {
        _postgres.SkipIfUnavailable();
        var (type, _) = await TypesAsync();
        var site = Unique("site");
        var created = await ConfigAdmin.PostAsync($"/api/v1/types/{type}/rules", new { ruleKey = "default_site", kind = "Default", fieldKey = "mac", value = site });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await Manager.PutAsync($"{Rules}/{type}", Body("mac,name"))).StatusCode);

        // People made it without a MAC, so the default filled one in; the sync sends none either, and still matches.
        var manual = await ManualAsync(type, "kiosk-1", new { });
        var discovery = await RegisterAsync();
        var linked = await ItemAsync(await discovery.PutAsync($"{Items}/external/k-{site}", new { typeKey = type, name = "kiosk-1" }), HttpStatusCode.OK);
        Assert.Equal(manual, linked.Id);
    }

    [Fact]
    public async Task Text_and_names_match_whatever_their_case_and_surrounding_spaces()
    {
        _postgres.SkipIfUnavailable();
        var (type, _) = await TypesAsync();
        Assert.Equal(HttpStatusCode.OK, (await Manager.PutAsync($"{Rules}/{type}", Body("serial", "mac,name"))).StatusCode);
        var serial = Unique("sn");
        var mac = Unique("aa");
        var bySerial = await ManualAsync(type, "lap-x", new { serial = $" {serial} " });
        var byMac = await ManualAsync(type, "Lap-Y", new { mac });
        var discovery = await RegisterAsync();

        var first = await ItemAsync(await discovery.PutAsync($"{Items}/external/x-{serial}", new { typeKey = type, name = "lap-x", ext = new { serial = serial.ToUpperInvariant() } }), HttpStatusCode.OK);
        Assert.Equal(bySerial, first.Id);
        var second = await ItemAsync(await discovery.PutAsync($"{Items}/external/y-{mac}", new { typeKey = type, name = "  LAP-y ", ext = new { mac = $"{mac.ToUpperInvariant()}  " } }), HttpStatusCode.OK);
        Assert.Equal(byMac, second.Id);
    }

    [Fact]
    public async Task Concurrent_syncs_claim_an_item_once()
    {
        _postgres.SkipIfUnavailable();
        var (type, _) = await TypesAsync();
        Assert.Equal(HttpStatusCode.OK, (await Manager.PutAsync($"{Rules}/{type}", Body("serial"))).StatusCode);
        var serial = Unique("SN");
        var manual = await ManualAsync(type, "lap", new { serial });
        var discovery = await RegisterAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            discovery.PutAsync($"{Items}/external/{i}-{serial}", new { typeKey = type, name = "lap", ext = new { serial } })));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.NotNull((await Manager.GetJsonAsync<ConfigurationItemDto>($"{Items}/{manual}")).ExternalId);

        // Retries of one external id racing each other all end on the same item.
        var other = Unique("SN");
        var target = await ManualAsync(type, "lap-2", new { serial = other });
        var retries = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            discovery.PutAsync($"{Items}/external/same-{other}", new { typeKey = type, name = "lap-2", ext = new { serial = other } })));
        foreach (var response in retries)
        {
            Assert.Equal(target, (await ItemAsync(response, HttpStatusCode.OK)).Id);
        }
    }
}
