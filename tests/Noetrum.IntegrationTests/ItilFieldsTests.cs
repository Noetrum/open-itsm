using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Built-in ITIL fields on incidents and service requests, end to end against real Postgres.</summary>
public sealed class ItilFieldsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ItilFieldsTests(PostgresFixture postgres)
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

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "itil-desk", "itsm-desk-managers");

    private static async Task<(WorkItemDto Item, string ETag)> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return ((await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.ToString());
    }

    private static async Task<JsonObject> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["errors"]!.AsObject();
    }

    [Fact]
    public async Task Incidents_and_requests_have_their_own_fields()
    {
        _postgres.SkipIfUnavailable();
        var (incident, etag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new
        {
            typeKey = "incident",
            title = "VPN down",
            category = "network",
            subcategory = "vpn",
            channel = "phone",
            severity = 1,
            impact = 1,
            urgency = 2,
            majorIncident = true,
        }), HttpStatusCode.Created);
        Assert.Equal(("network", "vpn", "phone", 1, true), (incident.Itil.Category, incident.Itil.Subcategory, incident.Itil.Channel, incident.Itil.Severity, incident.Itil.MajorIncident));

        // Requests don't have severity, and incidents don't have requested-for.
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "service_request", title = "Laptop", severity = 2 }))).ContainsKey("severity"));
        var person = await DeskManager.PersonIdAsync();
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "x", requestedForId = person }))).ContainsKey("requestedForId"));

        // Subcategories belong to their category; unknown values and the wrong shapes are refused.
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{incident.Id}", """{"subcategory":"laptop"}""", etag))).ContainsKey("subcategory"));
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{incident.Id}", """{"category":"cooking"}""", etag))).ContainsKey("category"));
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{incident.Id}", """{"severity":"high"}""", etag))).ContainsKey("severity"));

        var (patched, _) = await ReadAsync(await DeskManager.PatchAsync($"{WorkItems}/{incident.Id}", """{"category":"hardware","subcategory":"laptop","severity":null}""", etag));
        Assert.Equal(("hardware", "laptop", (int?)null), (patched.Itil.Category, patched.Itil.Subcategory, patched.Itil.Severity));

        // They can be filtered on.
        var filter = Uri.EscapeDataString($$"""{"and":[{"==":[{"var":"category"},"hardware"]},{"==":[{"var":"majorIncident"},true]}]}""");
        var page = await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={filter}&limit=100");
        Assert.Contains(page.Items, i => i.Id == incident.Id);
    }

    [Fact]
    public async Task Problems_and_changes_have_their_own_fields()
    {
        _postgres.SkipIfUnavailable();
        var (problem, problemEtag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new
        {
            typeKey = "problem",
            title = "VPN drops every Monday",
            category = "network",
            subcategory = "vpn",
            impact = 2,
            rootCause = "The certificate rotation job restarts the gateway.",
            knownError = true,
        }), HttpStatusCode.Created);
        Assert.Equal(("vpn", true, "The certificate rotation job restarts the gateway."), (problem.Itil.Subcategory, problem.Itil.KnownError, problem.Itil.RootCause));
        Assert.True((await ErrorsAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "problem", title = "x", severity = 1 }))).ContainsKey("severity"));

        var (fixedProblem, _) = await ReadAsync(await DeskManager.PatchAsync(
            $"{WorkItems}/{problem.Id}", """{"workaround":"Reconnect.","status":"resolved","resolutionCode":"root_cause_fixed"}""", problemEtag));
        Assert.Equal(("Reconnect.", "root_cause_fixed"), (fixedProblem.Itil.Workaround, fixedProblem.Itil.ResolutionCode));

        var (change, changeEtag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new
        {
            typeKey = "change",
            title = "Replace the VPN gateway",
            category = "network",
            changeType = "normal",
            risk = 2,
            plannedStartAt = "2027-01-09T22:00:00Z",
            plannedEndAt = "2027-01-10T01:00:00+01:00",
            backoutPlan = "Re-enable the old gateway.",
        }), HttpStatusCode.Created);
        Assert.Equal(("normal", 2, new DateTimeOffset(2027, 1, 10, 0, 0, 0, TimeSpan.Zero)), (change.Itil.ChangeType, change.Itil.Risk, change.Itil.PlannedEndAt));
        Assert.Equal("Re-enable the old gateway.", change.Itil.BackoutPlan);

        // The window can't run backwards, a change has no subcategory, and closing it needs a closure code.
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"plannedEndAt":"2027-01-09T21:00:00Z"}""", changeEtag))).ContainsKey("plannedEndAt"));
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"subcategory":"vpn"}""", changeEtag))).ContainsKey("subcategory"));
        var refused = await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"status":"resolved"}""", changeEtag));
        Assert.Contains("Closure code", refused["resolutionCode"]![0]!.GetValue<string>(), StringComparison.Ordinal);

        var filter = Uri.EscapeDataString("""{"and":[{"==":[{"var":"changeType"},"normal"]},{"<=":[{"var":"risk"},2]}]}""");
        Assert.Contains((await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={filter}&limit=100")).Items, i => i.Id == change.Id);

        // The change calendar's query: changes whose window overlaps a range (it ends exactly when the second starts).
        static string Overlapping(string from, string to) => Uri.EscapeDataString(
            $$"""{"and":[{"==":[{"var":"coreTypeKey"},"change"]},{"<":[{"var":"plannedStartAt"},"{{to}}"]},{">":[{"var":"plannedEndAt"},"{{from}}"]}]}""");
        Assert.Contains((await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={Overlapping("2027-01-09T23:00:00Z", "2027-01-11T00:00:00Z")}&limit=100")).Items, i => i.Id == change.Id);
        Assert.DoesNotContain((await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={Overlapping("2027-01-10T00:00:00Z", "2027-01-11T00:00:00Z")}&limit=100")).Items, i => i.Id == change.Id);
    }

    [Fact]
    public async Task Resolving_needs_a_resolution_code()
    {
        _postgres.SkipIfUnavailable();
        var (item, etag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "service_request", title = "New monitor" }), HttpStatusCode.Created);

        var refused = await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"status":"resolved"}""", etag));
        Assert.Contains("Fulfilment code", refused["resolutionCode"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"status":"resolved","resolutionCode":"solved_permanently"}""", etag))).ContainsKey("resolutionCode"));

        var (resolved, resolvedEtag) = await ReadAsync(await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"status":"resolved","resolutionCode":"fulfilled","resolutionNotes":"Delivered to desk 4."}""", etag));
        Assert.Equal(("fulfilled", "Delivered to desk 4."), (resolved.Itil.ResolutionCode, resolved.Itil.ResolutionNotes));

        // A resolved item can't lose its code.
        Assert.True((await ErrorsAsync(await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"resolutionCode":null}""", resolvedEtag))).ContainsKey("resolutionCode"));

        // Items resolved before codes were required stay editable.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
            await db.WorkItems.Where(w => w.Id == item.Id).ExecuteUpdateAsync(u => u.SetProperty(w => w.ResolutionCode, (string?)null), Ct);
        }

        var legacy = await DeskManager.GetAsync($"{WorkItems}/{item.Id}");
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"title":"New monitor (27 inch)"}""", legacy.Headers.ETag!.ToString())).StatusCode);

        // Tasks have no resolution fields, so nothing is required.
        var (task, taskEtag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "task", title = "Rack it" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{task.Id}", """{"status":"resolved"}""", taskEtag)).StatusCode);
    }

    [Fact]
    public async Task The_person_a_request_is_for_can_see_it()
    {
        _postgres.SkipIfUnavailable();
        var token = Guid.NewGuid().ToString("N")[..8];
        var manager = new ApiClient(_http!, $"itil-mgr-{token}");
        var newHire = new ApiClient(_http!, $"itil-hire-{token}");
        var bystander = new ApiClient(_http!, $"itil-other-{token}");
        var hireId = await newHire.PersonIdAsync();
        await bystander.PersonIdAsync();

        var (request, _) = await ReadAsync(await manager.PostAsync(WorkItems, new { typeKey = "service_request", title = "Laptop for my new hire", requestedForId = hireId, channel = "portal" }), HttpStatusCode.Created);
        Assert.Equal(hireId, request.Itil.RequestedFor!.Id);

        Assert.Equal(HttpStatusCode.OK, (await newHire.GetAsync($"{WorkItems}/{request.Id}")).StatusCode);
        Assert.Contains((await newHire.GetJsonAsync<WorkItemPage>($"{WorkItems}?limit=100")).Items, i => i.Id == request.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await bystander.GetAsync($"{WorkItems}/{request.Id}")).StatusCode);

        // Only real, active people.
        Assert.True((await ErrorsAsync(await manager.PostAsync(WorkItems, new { typeKey = "service_request", title = "x", requestedForId = Guid.NewGuid() }))).ContainsKey("requestedForId"));
    }

    [Fact]
    public async Task Integrations_record_their_channel()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "workitems.create", "workitems.read");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var integration = new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

        var (raised, _) = await ReadAsync(await integration.PostAsync(WorkItems, new { typeKey = "incident", title = "Disk full on db-01" }), HttpStatusCode.Created);
        Assert.Equal("api", raised.Itil.Channel);
        var (byPerson, _) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Printer jam" }), HttpStatusCode.Created);
        Assert.Null(byPerson.Itil.Channel);
    }

    private static readonly string[] YesNo = ["yes", "no"];

    [Fact]
    public async Task Change_risk_is_assessed_from_questions_by_a_set_fields_rule()
    {
        _postgres.SkipIfUnavailable();
        var admin = new ApiClient(_http!, "itil-cfg", "itsm-config-admins");
        var type = $"risky_{Guid.NewGuid():N}"[..24];
        async Task Created(string url, object body)
        {
            var response = await admin.PostAsync(url, body);
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        }

        await Created("/api/v1/types", new { key = type, name = "Assessed change", parentKey = "change" });
        await Created($"/api/v1/types/{type}/fields", new { key = "outage", label = "Causes an outage?", type = "Choice", options = YesNo, isRequired = true });
        await Created($"/api/v1/types/{type}/fields", new { key = "tested", label = "Tested in staging?", type = "Choice", options = YesNo, isRequired = true });
        await Created($"/api/v1/types/{type}/rules", new
        {
            ruleKey = "assess_risk",
            kind = "SetFields",
            assignments = JsonNode.Parse("""
                {"risk": {"if": [
                  {"and": [{"==": [{"var": "ext.outage"}, "yes"]}, {"==": [{"var": "ext.tested"}, "no"]}]}, 1,
                  {"or": [{"==": [{"var": "ext.outage"}, "yes"]}, {"==": [{"var": "ext.tested"}, "no"]}]}, 2,
                  3]}}
                """),
        });

        // The answers decide the risk, whatever the requester picked.
        var (change, etag) = await ReadAsync(await DeskManager.PostAsync(WorkItems, new
        {
            typeKey = type,
            title = "Upgrade the database",
            changeType = "normal",
            risk = 3,
            ext = new { outage = "yes", tested = "yes" },
        }), HttpStatusCode.Created);
        Assert.Equal(2, change.Itil.Risk);

        var (untested, _) = await ReadAsync(await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"ext":{"tested":"no"}}""", etag));
        Assert.Equal(1, untested.Itil.Risk);
    }
}
