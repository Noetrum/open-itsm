using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Monitoring alerts opening and resolving incidents, against real Postgres.</summary>
public sealed class AlertsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private static readonly int[] NotAnObject = [1, 2];

    private static readonly string[] AlertPermissions = ["workitems.create", "workitems.read", "workitems.update"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public AlertsTests(PostgresFixture postgres)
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

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Token(string clientId) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    private async Task<ApiClient> RegisterAsync()
    {
        var clientId = $"monitor-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, AlertPermissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return Token(clientId);
    }

    private static async Task<List<AlertResult>> SendAsync(ApiClient client, string format, object payload)
    {
        var response = await client.PostAsync($"/api/v1/alerts/{format}", payload);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return [.. (await response.Content.ReadFromJsonAsync<AlertIngestResult>(ApiClient.Json, Ct))!.Alerts];
    }

    private static object Alertmanager(string status, params (string Fingerprint, string StartsAt, string Severity)[] alerts) => new
    {
        version = "4",
        status,
        alerts = alerts.Select(a => new
        {
            status,
            labels = new Dictionary<string, string> { ["alertname"] = "DiskFull", ["severity"] = a.Severity, ["instance"] = "db-1" },
            annotations = new { summary = "Disk is 95% full", description = "Free space on /var is low." },
            startsAt = a.StartsAt,
            endsAt = "0001-01-01T00:00:00Z",
            fingerprint = a.Fingerprint,
            generatorURL = "http://prometheus/graph",
        }),
    };

    [Fact]
    public async Task Alertmanager_alerts_open_incidents_once_per_episode_and_resolve_them()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var fp = Guid.NewGuid().ToString("N")[..16];

        var opened = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T10:00:00Z", "critical"), (fp + "b", "2026-12-26T10:00:00Z", "warning")));
        Assert.All(opened, r => Assert.Equal(AlertOutcome.Created, r.Outcome));
        var item = await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}");
        Assert.Equal(("DiskFull: Disk is 95% full", 1, "monitoring", "incident"), (item.Title, item.Priority, item.Itil.Channel, item.TypeKey));
        Assert.Contains("instance=db-1", item.Description, StringComparison.Ordinal);
        Assert.Equal(3, (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[1].WorkItemId}")).Priority);

        // Alertmanager re-sends firing alerts on every repeat interval.
        var repeat = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T10:00:00Z", "critical")));
        Assert.Equal((AlertOutcome.Existing, opened[0].WorkItemId), (repeat[0].Outcome, repeat[0].WorkItemId));

        // A code the sender names wins over the "alert cleared" default.
        var resolved = await SendAsync(monitor, "alertmanager?resolutionCode=solved_workaround", Alertmanager("resolved", (fp, "2026-12-26T10:00:00Z", "critical")));
        Assert.Equal(AlertOutcome.Resolved, resolved[0].Outcome);
        var cleared = await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}");
        Assert.Equal((StateCategory.Resolved, "solved_workaround"), (cleared.StateCategory, cleared.Itil.ResolutionCode));
        Assert.Equal(AlertOutcome.AlreadyResolved, (await SendAsync(monitor, "alertmanager?resolutionCode=solved_workaround", Alertmanager("resolved", (fp, "2026-12-26T10:00:00Z", "critical"))))[0].Outcome);

        // The next time it fires is a new episode, so a new incident.
        var again = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T12:30:00Z", "critical")));
        Assert.Equal(AlertOutcome.Created, again[0].Outcome);
        Assert.NotEqual(opened[0].WorkItemId, again[0].WorkItemId);
    }

    [Fact]
    public async Task A_flapping_alert_notes_its_latest_incident_instead_of_opening_more()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var fp = Guid.NewGuid().ToString("N")[..16];
        string Started(int episode) => $"2026-12-26T1{episode}:00:00Z";

        // Three episodes in quick succession open three incidents (the default limit per hour).
        var incidents = new List<Guid>();
        for (var episode = 0; episode < 3; episode++)
        {
            var opened = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, Started(episode), "critical")));
            Assert.Equal(AlertOutcome.Created, opened[0].Outcome);
            incidents.Add(opened[0].WorkItemId!.Value);
            Assert.Equal(AlertOutcome.Resolved, (await SendAsync(monitor, "alertmanager", Alertmanager("resolved", (fp, Started(episode), "critical"))))[0].Outcome);
        }

        // The fourth is noted on the latest incident; its repeats change nothing, and its resolve finds no incident.
        var flapping = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, Started(3), "critical")));
        Assert.Equal((AlertOutcome.Flapping, incidents[2]), (flapping[0].Outcome, flapping[0].WorkItemId!.Value));
        Assert.Equal(AlertOutcome.Flapping, (await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, Started(3), "critical"))))[0].Outcome);
        Assert.Equal(AlertOutcome.Ignored, (await SendAsync(monitor, "alertmanager", Alertmanager("resolved", (fp, Started(3), "critical"))))[0].Outcome);

        var timeline = await (await Root.GetAsync($"/api/v1/work-items/{incidents[2]}/timeline")).Content.ReadAsStringAsync(Ct);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(timeline, "flapping"));

        // Another alert from the same tool isn't affected.
        Assert.Equal(AlertOutcome.Created, (await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp + "x", Started(4), "warning"))))[0].Outcome);
    }

    [Fact]
    public async Task Cleared_alerts_resolve_as_alert_cleared_unless_an_administrator_deactivated_it()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var fp = Guid.NewGuid().ToString("N")[..16];

        var first = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T10:00:00Z", "critical")));
        Assert.Equal(AlertOutcome.Resolved, (await SendAsync(monitor, "alertmanager", Alertmanager("resolved", (fp, "2026-12-26T10:00:00Z", "critical"))))[0].Outcome);
        var cleared = await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{first[0].WorkItemId}");
        Assert.Equal((StateCategory.Resolved, "alert_cleared"), (cleared.StateCategory, cleared.Itil.ResolutionCode));

        // Deactivated, it's no longer a default, so incidents wait for a person.
        await SetAlertClearedActiveAsync(false);
        try
        {
            var second = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T12:00:00Z", "critical")));
            var unresolved = await SendAsync(monitor, "alertmanager", Alertmanager("resolved", (fp, "2026-12-26T12:00:00Z", "critical")));
            Assert.Equal(AlertOutcome.Failed, unresolved[0].Outcome);
            Assert.Contains("resolutionCode", unresolved[0].Error, StringComparison.Ordinal);
            Assert.Equal(StateCategory.New, (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{second[0].WorkItemId}")).StateCategory);
        }
        finally
        {
            await SetAlertClearedActiveAsync(true);
        }
    }

    private async Task SetAlertClearedActiveAsync(bool active)
    {
        var read = await Root.GetAsync("/api/v1/lists/incident_resolution_code");
        var list = (await read.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!;
        var values = list["values"]!.AsArray();
        Assert.Contains(values, v => v!["key"]!.GetValue<string>() == "alert_cleared");
        var items = new JsonArray([.. values.Select(v => (JsonNode?)new JsonObject
        {
            ["key"] = v!["key"]!.DeepClone(),
            ["label"] = v["label"]!.DeepClone(),
            ["sortOrder"] = v["sortOrder"]!.DeepClone(),
            ["isActive"] = v["key"]!.GetValue<string>() == "alert_cleared" ? active : v["isActive"]!.DeepClone(),
        })]);

        var updated = await Root.SendIfMatchAsync(HttpMethod.Put, "/api/v1/lists/incident_resolution_code",
            new JsonObject { ["name"] = list["name"]!.DeepClone(), ["items"] = items }, read.Headers.ETag!.Tag);
        Assert.True(updated.StatusCode == HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_refused_alert_leaves_nothing_for_the_next_one_to_save()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var fp = Guid.NewGuid().ToString("N")[..16];
        var opened = await SendAsync(monitor, "alertmanager", Alertmanager("firing", (fp, "2026-12-26T10:00:00Z", "critical")));

        // The resolve is refused (no such resolution code); the trigger after it in the same request saves.
        var payload = new
        {
            version = "4",
            status = "resolved",
            alerts = new[]
            {
                new { status = "resolved", labels = new { alertname = "DiskFull" }, startsAt = "2026-12-26T10:00:00Z", fingerprint = fp },
                new { status = "firing", labels = new { alertname = "DiskFull" }, startsAt = "2026-12-26T10:00:00Z", fingerprint = fp + "x" },
            },
        };
        var results = await SendAsync(monitor, "alertmanager?resolutionCode=no_such_code", payload);
        Assert.Equal([AlertOutcome.Failed, AlertOutcome.Created], results.Select(r => r.Outcome));
        Assert.Equal(StateCategory.New, (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}")).StateCategory);
    }

    [Fact]
    public async Task Long_titles_are_cut_without_splitting_characters_and_alert_ids_are_reserved()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var title = new string('a', 198) + "\U0001F525bb";
        var opened = await SendAsync(monitor, "generic", new { dedupKey = Guid.NewGuid().ToString("N"), action = "trigger", title });
        Assert.Equal(AlertOutcome.Created, opened[0].Outcome);
        Assert.Equal(new string('a', 198) + "…", (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}")).Title);

        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PutAsync("/api/v1/types/incident/items/external/alert:mine", new { title = "Sync" })).StatusCode);
    }

    [Fact]
    public async Task Each_integration_only_reaches_its_own_alerts()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var other = await RegisterAsync();
        var key = $"db-1/disk {Guid.NewGuid():N}";

        var opened = await SendAsync(monitor, "generic", new { dedupKey = key, action = "trigger", title = "Disk full", severity = "error" });
        Assert.Equal(AlertOutcome.Created, opened[0].Outcome);
        Assert.Equal(2, (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}")).Priority);

        Assert.Equal(AlertOutcome.Ignored, (await SendAsync(other, "generic", new { dedupKey = key, action = "resolve" }))[0].Outcome);
        Assert.Equal(StateCategory.New, (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{opened[0].WorkItemId}")).StateCategory);
        Assert.Equal(AlertOutcome.Resolved, (await SendAsync(monitor, "generic?resolutionCode=solved_permanently", new { dedupKey = key, action = "resolve" }))[0].Outcome);
    }

    [Fact]
    public async Task Alerts_come_from_integrations_as_incidents_in_known_formats()
    {
        _postgres.SkipIfUnavailable();
        var monitor = await RegisterAsync();
        var alert = new { dedupKey = "x", action = "trigger", title = "Disk full" };

        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync("/api/v1/alerts/generic", alert)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PostAsync("/api/v1/alerts/nagios", alert)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PostAsync("/api/v1/alerts/generic?type=task", alert)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await monitor.PostAsync("/api/v1/alerts/generic?type=nope", alert)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PostAsync("/api/v1/alerts/generic", new { dedupKey = "x", action = "explode" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PostAsync("/api/v1/alerts/alertmanager", NotAnObject)).StatusCode);

        // An element is sent as it was written.
        using var repeated = JsonDocument.Parse("""{"dedupKey":"x","action":"trigger","title":"Disk full","title":"Disk fine"}""");
        Assert.Equal(HttpStatusCode.BadRequest, (await monitor.PostAsync("/api/v1/alerts/generic", repeated.RootElement)).StatusCode);
    }
}
