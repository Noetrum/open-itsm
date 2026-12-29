using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Integrations;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Webhooks and the event feed against real Postgres: thin, signed CloudEvents only for clients holding
/// events.read, conditions, retries with dead-lettering and redelivery, and the cursor-based feed.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class WebhooksTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly FakeReceiver _receiver = new();

    public WebhooksTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Integrations:Webhooks:MaxAttempts", "2")
            // The tests share a database, so each new work item also queues deliveries for the other tests' webhooks.
            .WithSetting("Integrations:Webhooks:BatchSize", "200")
            .WithServices(services =>
            {
                services.AddSingleton<TimeProvider>(_time);
                services.AddHttpClient(WebhookDeliveryWorker.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _receiver);
            });
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
        _receiver.Dispose();
    }

    private static readonly string[] OnCreated = ["workitem.created"];

    private static readonly string[] OnCreatedAndUpdated = ["workitem.created", "workitem.updated"];

    private static readonly string[] EventsRead = ["events.read"];

    private static readonly string[] UnknownType = ["workitem.deleted"];

    private static readonly string[] EventsReadIntegrationsManage = ["events.read", "integrations.manage"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Token(string clientId) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    private OutboxDispatcher Dispatcher => _factory!.Services.GetRequiredService<OutboxDispatcher>();

    private WebhookDeliveryWorker Worker => _factory!.Services.GetRequiredService<WebhookDeliveryWorker>();

    private static string UniqueUrl() => $"https://hooks.example.com/{Guid.NewGuid():N}";

    private async Task DrainOutboxAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            if (await Dispatcher.DispatchBatchAsync(Ct) == 0)
            {
                return;
            }
        }

        Assert.Fail("The outbox never drained.");
    }

    private async Task<string> RegisterAsync(params string[] permissions)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        var network = await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" });
        Assert.Equal(HttpStatusCode.Created, network.StatusCode);
        return clientId;
    }

    private async Task<CreatedWebhookDto> CreateWebhookAsync(string clientId, string url, string[] eventTypes, JsonNode? condition = null)
    {
        var response = await Root.PostAsync("/api/v1/integrations/webhooks", new { clientId, name = "Receiver", url, eventTypes, condition });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return (await response.Content.ReadFromJsonAsync<CreatedWebhookDto>(ApiClient.Json, Ct))!;
    }

    private async Task<Guid> CreateItemAsync(string title = "Printer on fire")
    {
        var response = await Alice.PostAsync("/api/v1/work-items", new { typeKey = "incident", title, priority = 3 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["id"]!.GetValue<Guid>();
    }

    private async Task<IReadOnlyList<WebhookDeliveryDto>> DeliveriesAsync(Guid webhookId) =>
        await Root.GetJsonAsync<List<WebhookDeliveryDto>>($"/api/v1/integrations/webhooks/{webhookId}/deliveries");

    [Fact]
    public async Task Events_are_sent_as_signed_thin_cloud_events()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, OnCreated);
        Assert.StartsWith("whsec_", webhook.Secret, StringComparison.Ordinal);

        var itemId = await CreateItemAsync("Secret project codename");
        await DrainOutboxAsync();
        Assert.True(await Worker.DeliverBatchAsync(Ct) >= 1);

        var request = Assert.Single(_receiver.RequestsTo(url));
        Assert.Equal("application/cloudevents+json", request.ContentType);
        var body = JsonNode.Parse(request.Body)!.AsObject();
        Assert.Equal("1.0", body["specversion"]!.GetValue<string>());
        Assert.Equal("workitem.created", body["type"]!.GetValue<string>());
        Assert.Equal($"workitems/{itemId:D}", body["subject"]!.GetValue<string>());
        Assert.Equal("incident", body["data"]!["typeKey"]!.GetValue<string>());

        // Thin events: ids and types only, never field values.
        Assert.DoesNotContain("Secret project codename", request.Body, StringComparison.Ordinal);
        Assert.Null(body["data"]!["title"]);

        // Standard Webhooks signature over id.timestamp.body.
        var key = Convert.FromBase64String(webhook.Secret["whsec_".Length..]);
        var expected = "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{request.WebhookId}.{request.Timestamp}.{request.Body}")));
        Assert.Equal(expected, request.Signature);

        var delivery = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.Succeeded, delivery.Status);
        Assert.Equal(request.WebhookId, delivery.Id.ToString("D"));
        Assert.Equal(1, delivery.Attempts);
    }

    [Fact]
    public async Task Clients_without_events_read_get_nothing()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync();
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, OnCreated);

        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);

        Assert.Empty(_receiver.RequestsTo(url));
        Assert.Empty(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await Token(clientId).GetAsync("/api/v1/events")).StatusCode);
    }

    [Fact]
    public async Task Configuration_item_events_also_need_cmdb_read()
    {
        _postgres.SkipIfUnavailable();
        string[] ciEvents = ["ci.created", "ci.updated"];
        var eventsOnly = await RegisterAsync(EventsRead);
        var discovery = await RegisterAsync("events.read", "cmdb.read", "cmdb.manage");
        var revoked = await RegisterAsync("events.read", "cmdb.read");
        var (blindUrl, seeingUrl, revokedUrl) = (UniqueUrl(), UniqueUrl(), UniqueUrl());
        var blind = await CreateWebhookAsync(eventsOnly, blindUrl, ciEvents);
        await CreateWebhookAsync(discovery, seeingUrl, ciEvents);
        var lost = await CreateWebhookAsync(revoked, revokedUrl, ciEvents);

        // Created, resent unchanged (no event), then renamed.
        var sync = Token(discovery);
        var url = $"/api/v1/cmdb/items/external/db-{Guid.NewGuid():N}";
        var created = await sync.PutAsync(url, new { typeKey = "server", name = "Secret host" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var itemId = (await created.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["id"]!.GetValue<Guid>();
        Assert.Equal(HttpStatusCode.OK, (await sync.PutAsync(url, new { name = "Secret host" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sync.PutAsync(url, new { name = "Renamed host" })).StatusCode);
        await DrainOutboxAsync();

        // Losing cmdb.read after deliveries were queued stops them too.
        var path = $"/api/v1/integrations/clients/{revoked}/permissions";
        var current = await Root.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = EventsRead }, current.Headers.ETag!.ToString())).StatusCode);
        await Worker.DeliverBatchAsync(Ct);

        Assert.Empty(await DeliveriesAsync(blind.Webhook.Id));
        Assert.Empty(_receiver.RequestsTo(blindUrl));
        Assert.Empty(_receiver.RequestsTo(revokedUrl));
        var stopped = await DeliveriesAsync(lost.Webhook.Id);
        Assert.Equal(2, stopped.Count);
        Assert.All(stopped, d => Assert.Equal(WebhookDeliveryState.DeadLettered, d.Status));
        var received = _receiver.RequestsTo(seeingUrl).Select(r => JsonNode.Parse(r.Body)!).ToList();
        Assert.Equal(["ci.created", "ci.updated"], received.Select(e => e["type"]!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.All(received, e => Assert.Equal($"configuration-items/{itemId:D}", e["subject"]!.GetValue<string>()));
        Assert.All(received, e => Assert.DoesNotContain("host", e.ToJsonString(), StringComparison.Ordinal));
        var updated = received.Single(e => e["type"]!.GetValue<string>() == "ci.updated")["data"]!;
        Assert.Equal(["name"], updated["changedFields"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal("Active", updated["status"]!.GetValue<string>());

        // The feed hides them from callers without cmdb.read.
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(HttpStatusCode.Forbidden, (await Token(eventsOnly).GetAsync("/api/v1/events?types=ci.created")).StatusCode);
        Assert.DoesNotContain(await ReadAllEventsAsync(Token(eventsOnly)), e => e.Type.StartsWith("ci.", StringComparison.Ordinal));
        Assert.Contains(await ReadAllEventsAsync(sync), e => e.Type == "ci.created" && e.Subject == $"configuration-items/{itemId:D}");
    }

    private static async Task<List<CloudEventDto>> ReadAllEventsAsync(ApiClient reader)
    {
        var events = new List<CloudEventDto>();
        long cursor = 0;
        while (true)
        {
            var page = await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={cursor}&limit=500");
            events.AddRange(page.Events);
            cursor = page.Cursor;
            if (!page.HasMore)
            {
                return events;
            }
        }
    }

    [Fact]
    public async Task Conditions_filter_events_and_fail_closed()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var tasksOnly = UniqueUrl();
        var broken = UniqueUrl();
        await CreateWebhookAsync(clientId, tasksOnly, OnCreated, JsonNode.Parse("""{"==": [{"var": "data.typeKey"}, "task"]}"""));

        // The API rejects unknown operators, but one stored earlier (e.g. before an operator was retired)
        // can't be evaluated: nothing is sent.
        var brokenHook = await CreateWebhookAsync(clientId, broken, OnCreated);
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>();
            var stored = await db.Webhooks.SingleAsync(w => w.Id == brokenHook.Webhook.Id, Ct);
            stored.Update(stored.Name, stored.Url, stored.EventTypes, JsonNode.Parse("""{"retired_operator": [1]}""")!.AsObject(), isEnabled: true, _time.GetUtcNow());
            await db.SaveChangesAsync(Ct);
        }

        await CreateItemAsync();
        var task = await Alice.PostAsync("/api/v1/work-items", new { typeKey = "task", title = "Swap toner", priority = 3 });
        Assert.Equal(HttpStatusCode.Created, task.StatusCode);
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);

        var request = Assert.Single(_receiver.RequestsTo(tasksOnly));
        Assert.Equal("task", JsonNode.Parse(request.Body)!["data"]!["typeKey"]!.GetValue<string>());
        Assert.Empty(_receiver.RequestsTo(broken));
    }

    [Fact]
    public async Task Failing_deliveries_are_retried_dead_lettered_and_can_be_redelivered()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, OnCreated);
        _receiver.Fail(url, HttpStatusCode.ServiceUnavailable);

        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);

        var first = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.Pending, first.Status);
        Assert.Equal(1, first.Attempts);
        Assert.Equal(503, first.LastStatusCode);
        Assert.True(first.NextAttemptAt > _time.GetUtcNow());

        // Not due yet: nothing is sent.
        await Worker.DeliverBatchAsync(Ct);
        Assert.Single(_receiver.RequestsTo(url));

        _time.Advance(TimeSpan.FromMinutes(1));
        await Worker.DeliverBatchAsync(Ct);
        var dead = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.DeadLettered, dead.Status);
        Assert.Equal(2, dead.Attempts);
        Assert.Null(dead.NextAttemptAt);
        Assert.Equal(2, _receiver.RequestsTo(url).Count);

        _receiver.Recover(url);
        var redelivered = await Root.PostAsync($"/api/v1/integrations/webhooks/{webhook.Webhook.Id}/deliveries/{dead.Id}/redeliver", new { });
        Assert.Equal(HttpStatusCode.OK, redelivered.StatusCode);
        await Worker.DeliverBatchAsync(Ct);

        var done = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.Succeeded, done.Status);
        var requests = _receiver.RequestsTo(url);
        Assert.Equal(3, requests.Count);

        // The same webhook-id on every attempt, so receivers can de-duplicate.
        Assert.Single(requests.Select(r => r.WebhookId).Distinct());
    }

    [Fact]
    public async Task Gone_dead_letters_at_once()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, OnCreated);
        _receiver.Fail(url, HttpStatusCode.Gone);

        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);

        var delivery = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.DeadLettered, delivery.Status);
        Assert.Equal(1, delivery.Attempts);
    }

    [Fact]
    public async Task Pending_deliveries_stop_when_the_client_loses_events_read()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, OnCreated);

        await CreateItemAsync();
        await DrainOutboxAsync();

        var path = $"/api/v1/integrations/clients/{clientId}/permissions";
        var current = await Root.GetAsync(path);
        var revoked = await Root.SendIfMatchAsync(HttpMethod.Put, path, new { permissions = Array.Empty<string>() }, current.Headers.ETag?.ToString() ?? string.Empty);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        await Worker.DeliverBatchAsync(Ct);
        Assert.Empty(_receiver.RequestsTo(url));
        var delivery = Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));
        Assert.Equal(WebhookDeliveryState.DeadLettered, delivery.Status);
        Assert.Contains("events.read", delivery.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_event_feed_pages_settled_events_with_a_cursor()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var reader = Token(clientId);

        // Skip past everything earlier tests recorded, once it has settled.
        _time.Advance(TimeSpan.FromSeconds(3));
        var start = (await reader.GetJsonAsync<EventPage>("/api/v1/events?after=0&limit=500")).Cursor;
        while ((await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={start}&limit=500")) is { HasMore: true } more)
        {
            start = more.Cursor;
        }

        start = (await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={start}&limit=500")).Cursor;

        var first = await CreateItemAsync("Feed one");
        var second = await CreateItemAsync("Feed two");
        await DrainOutboxAsync();

        // Not settled yet: the feed holds them back so a late commit can't be skipped.
        Assert.Empty((await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={start}")).Events);

        _time.Advance(TimeSpan.FromSeconds(3));
        var page = await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={start}&limit=1&types=workitem.created");
        var evt = Assert.Single(page.Events);
        Assert.True(page.HasMore);
        Assert.Equal($"workitems/{first:D}", evt.Subject);
        Assert.Equal("/noetrum", evt.Source);
        Assert.DoesNotContain("Feed one", evt.Data.ToJsonString(), StringComparison.Ordinal);

        var next = await reader.GetJsonAsync<EventPage>($"/api/v1/events?after={page.Cursor}&limit=1&types=workitem.created");
        Assert.Equal($"workitems/{second:D}", Assert.Single(next.Events).Subject);
        Assert.False(next.HasMore);

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync("/api/v1/events?types=workitem.deleted")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync("/api/v1/events?limit=501")).StatusCode);
    }

    [Fact]
    public async Task Webhook_settings_are_validated()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);

        async Task<HttpStatusCode> CreateAsync(object body) => (await Root.PostAsync("/api/v1/integrations/webhooks", body)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = "http://hooks.example.com/a", eventTypes = OnCreated }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = "https://10.1.2.3/a", eventTypes = OnCreated }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = "https://169.254.169.254/latest", eventTypes = OnCreated }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = "https://localhost/a", eventTypes = OnCreated }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = "https://user:pw@hooks.example.com/a", eventTypes = OnCreated }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = UniqueUrl(), eventTypes = Array.Empty<string>() }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = UniqueUrl(), eventTypes = UnknownType }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId, name = "x", url = UniqueUrl(), eventTypes = OnCreated, condition = JsonNode.Parse("""{"shell": ["rm"]}""") }));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(new { clientId = "client-unknown", name = "x", url = UniqueUrl(), eventTypes = OnCreated }));
    }

    [Fact]
    public async Task Webhooks_need_etags_and_secrets_rotate()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var created = await CreateWebhookAsync(clientId, url, OnCreated);
        var path = $"/api/v1/integrations/webhooks/{created.Webhook.Id}";

        var listed = await Root.GetJsonAsync<List<WebhookDto>>($"/api/v1/integrations/webhooks?clientId={clientId}");
        Assert.Equal(created.Webhook.Id, Assert.Single(listed).Id);
        Assert.DoesNotContain("whsec_", await (await Root.GetAsync(path)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var update = new { name = "Renamed", url, eventTypes = OnCreatedAndUpdated, isEnabled = true };
        Assert.Equal((HttpStatusCode)428, (await Root.PutAsync(path, update)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Root.SendIfMatchAsync(HttpMethod.Put, path, update, "\"1\"")).StatusCode);

        var etag = (await Root.GetAsync(path)).Headers.ETag?.ToString() ?? string.Empty;
        var updated = await Root.SendIfMatchAsync(HttpMethod.Put, path, update, etag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(OnCreatedAndUpdated, (await updated.Content.ReadFromJsonAsync<WebhookDto>(ApiClient.Json, Ct))!.EventTypes);

        etag = updated.Headers.ETag?.ToString() ?? string.Empty;
        var rotated = await Root.SendIfMatchAsync(HttpMethod.Post, $"{path}/rotate-secret", null, etag);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var secret = (await rotated.Content.ReadFromJsonAsync<WebhookSecretDto>(ApiClient.Json, Ct))!.Secret;
        Assert.NotEqual(created.Secret, secret);

        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);
        var request = Assert.Single(_receiver.RequestsTo(url));
        var key = Convert.FromBase64String(secret["whsec_".Length..]);
        Assert.Equal("v1," + Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{request.WebhookId}.{request.Timestamp}.{request.Body}"))), request.Signature);

        var deleted = await Root.SendIfMatchAsync(HttpMethod.Delete, path, null, rotated.Headers.ETag?.ToString() ?? string.Empty);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Secrets_are_encrypted_in_the_database()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var created = await CreateWebhookAsync(clientId, UniqueUrl(), OnCreated);

        var stored = await StoredSecretAsync(created.Webhook.Id);
        Assert.StartsWith("enc1:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(created.Secret["whsec_".Length..], stored, StringComparison.Ordinal);

        var path = $"/api/v1/integrations/webhooks/{created.Webhook.Id}";
        var etag = (await Root.GetAsync(path)).Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Post, $"{path}/rotate-secret", null, etag)).StatusCode);
        var rotated = await StoredSecretAsync(created.Webhook.Id);
        Assert.StartsWith("enc1:", rotated, StringComparison.Ordinal);
        Assert.NotEqual(stored, rotated);
    }

    [Fact]
    public async Task Plain_secrets_from_before_encryption_are_encrypted_and_keep_signing()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var url = UniqueUrl();
        var created = await CreateWebhookAsync(clientId, url, OnCreated);
        await StoreSecretAsync(created.Webhook.Id, created.Secret);
        var encryption = _factory!.Services.GetRequiredService<WebhookSecretEncryptionWorker>();

        Assert.Equal(1, await encryption.EncryptAsync(Ct));
        Assert.Equal(0, await encryption.EncryptAsync(Ct));

        Assert.StartsWith("enc1:", await StoredSecretAsync(created.Webhook.Id), StringComparison.Ordinal);
        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);
        var request = Assert.Single(_receiver.RequestsTo(url));
        Assert.Equal(WebhookSignatures.Sign(created.Secret, request.WebhookId, long.Parse(request.Timestamp, System.Globalization.CultureInfo.InvariantCulture), request.Body), request.Signature);
    }

    [Fact]
    public async Task An_unreadable_secret_sends_nothing_and_holds_up_no_other_webhook()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var (brokenUrl, healthyUrl) = (UniqueUrl(), UniqueUrl());
        var broken = await CreateWebhookAsync(clientId, brokenUrl, OnCreated);
        var healthy = await CreateWebhookAsync(clientId, healthyUrl, OnCreated);
        // Another webhook's value: encrypted with the right key, but bound to the other id.
        await StoreSecretAsync(broken.Webhook.Id, await StoredSecretAsync(healthy.Webhook.Id));

        await CreateItemAsync();
        await DrainOutboxAsync();
        await Worker.DeliverBatchAsync(Ct);

        Assert.Empty(_receiver.RequestsTo(brokenUrl));
        Assert.Single(_receiver.RequestsTo(healthyUrl));
        var delivery = Assert.Single(await Root.GetJsonAsync<List<WebhookDeliveryDto>>($"/api/v1/integrations/webhooks/{broken.Webhook.Id}/deliveries"));
        Assert.Contains("can't be decrypted", delivery.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_key_no_secret_is_created_or_replaced()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var existing = await CreateWebhookAsync(clientId, UniqueUrl(), OnCreated);
        using var factory = IntegrationFactory.Create(_postgres.ConnectionString!).WithSetting("Integrations:Webhooks:SecretKey", "");
        using var http = factory.CreateClient();
        var root = new ApiClient(http, IntegrationFactory.RootSubject);
        const string webhooks = "/api/v1/integrations/webhooks";

        var created = await root.PostAsync(webhooks, new { clientId, name = "Refused", url = UniqueUrl(), eventTypes = OnCreated });
        var etag = (await root.GetAsync($"{webhooks}/{existing.Webhook.Id}")).Headers.ETag!.ToString();
        var rotated = await root.SendIfMatchAsync(HttpMethod.Post, $"{webhooks}/{existing.Webhook.Id}/rotate-secret", null, etag);

        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        Assert.Contains("Integrations:Webhooks:SecretKey", await created.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, rotated.StatusCode);
        Assert.Single(await root.GetJsonAsync<List<WebhookDto>>($"{webhooks}?clientId={clientId}"));
    }

    private async Task<string> StoredSecretAsync(Guid webhookId)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>().Webhooks.Where(w => w.Id == webhookId).Select(w => w.Secret).SingleAsync(Ct);
    }

    private async Task StoreSecretAsync(Guid webhookId, string stored)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var webhooks = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>().Webhooks;
        Assert.Equal(1, await webhooks.Where(w => w.Id == webhookId).ExecuteUpdateAsync(set => set.SetProperty(w => w.Secret, stored), Ct));
    }

    [Fact]
    public async Task Integrations_cant_manage_their_own_webhooks()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsReadIntegrationsManage);
        var self = Token(clientId);
        var response = await self.PostAsync("/api/v1/integrations/webhooks", new { clientId, name = "Mine", url = UniqueUrl(), eventTypes = OnCreated });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var other = await RegisterAsync(EventsRead);
        var allowed = await self.PostAsync("/api/v1/integrations/webhooks", new { clientId = other, name = "Theirs", url = UniqueUrl(), eventTypes = OnCreated });
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task Old_events_are_pruned()
    {
        _postgres.SkipIfUnavailable();
        var clientId = await RegisterAsync(EventsRead);
        var webhook = await CreateWebhookAsync(clientId, UniqueUrl(), OnCreated);
        await CreateItemAsync();
        await DrainOutboxAsync();
        Assert.Single(await DeliveriesAsync(webhook.Webhook.Id));

        _time.Advance(TimeSpan.FromDays(31));
        Assert.True(await Worker.PruneAsync(Ct) >= 1);
        Assert.Empty(await DeliveriesAsync(webhook.Webhook.Id));
    }

    private sealed record ReceivedRequest(string Url, string? ContentType, string WebhookId, string Timestamp, string Signature, string Body);

    /// <summary>Stands in for receivers on the internet: records requests and answers per URL.</summary>
    private sealed class FakeReceiver : HttpMessageHandler
    {
        private readonly ConcurrentQueue<ReceivedRequest> _requests = new();
        private readonly ConcurrentDictionary<string, HttpStatusCode> _failing = new(StringComparer.Ordinal);

        public void Fail(string url, HttpStatusCode status) => _failing[url] = status;

        public void Recover(string url) => _failing.TryRemove(url, out _);

        public List<ReceivedRequest> RequestsTo(string url) => [.. _requests.Where(r => r.Url == url)];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.AbsoluteUri ?? string.Empty;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            _requests.Enqueue(new ReceivedRequest(
                url,
                request.Content?.Headers.ContentType?.MediaType,
                Header(request, "webhook-id"),
                Header(request, "webhook-timestamp"),
                Header(request, "webhook-signature"),
                body));
            return new HttpResponseMessage(_failing.TryGetValue(url, out var status) ? status : HttpStatusCode.NoContent);
        }

        private static string Header(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : string.Empty;
    }
}
