using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Access;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// The AddNote, Notify and CallWebhook automation actions end to end against real Postgres: notes and notifications
/// reach people through the normal paths, and webhook calls reach only the one webhook named, which its owner
/// must have subscribed to <c>automation.webhook</c>.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class AutomationActionsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string AutomationWebhook = "automation.webhook";

    private static readonly string[] AutomationOnly = [AutomationWebhook];

    private static readonly string[] OnCreated = ["workitem.created"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly Receiver _receiver = new();

    public AutomationActionsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient AutomationAdmin => new(_http!, "automation-admin");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Alice => new(_http!, "alice");

    private OutboxDispatcher Dispatcher => _factory!.Services.GetRequiredService<OutboxDispatcher>();

    private WebhookDeliveryWorker Worker => _factory!.Services.GetRequiredService<WebhookDeliveryWorker>();

    private static string UniqueUrl() => $"https://hooks.example.com/{Guid.NewGuid():N}";

    private async Task DrainAsync()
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

    private async Task GrantAutomationAdminAsync()
    {
        var me = await AutomationAdmin.GetJsonAsync<MeResponse>("/api/v1/me");
        if (me.Roles.Contains("automation_admin"))
        {
            return;
        }

        var personId = await AutomationAdmin.PersonIdAsync();
        var response = await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "automation_admin", personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> CreateWebhookAsync(string clientId, string url, string[] eventTypes)
    {
        var response = await Root.PostAsync("/api/v1/integrations/webhooks", new { clientId, name = $"Hook {Guid.NewGuid():N}"[..20], url, eventTypes });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["webhook"]!["id"]!.GetValue<Guid>();
    }

    [Fact]
    public async Task Rules_add_notes_notify_people_and_call_only_the_named_webhook()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, ["events.read"]);
        var targetUrl = UniqueUrl();
        var otherUrl = UniqueUrl();
        var target = await CreateWebhookAsync(clientId, targetUrl, AutomationOnly);
        var other = await CreateWebhookAsync(clientId, otherUrl, AutomationOnly);
        var notOptedIn = await CreateWebhookAsync(clientId, UniqueUrl(), OnCreated);

        // Automation admins see the webhooks that opted in, without URLs; nobody else sees the list.
        await GrantAutomationAdminAsync();
        var targetsResponse = await AutomationAdmin.GetAsync("/api/v1/automation/webhook-targets");
        var targetsJson = await targetsResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, targetsResponse.StatusCode);
        Assert.DoesNotContain("hooks.example.com", targetsJson, StringComparison.Ordinal);
        var targets = (await AutomationAdmin.GetJsonAsync<List<WebhookTarget>>("/api/v1/automation/webhook-targets")).Select(t => t.Id).ToList();
        Assert.Contains(target, targets);
        Assert.Contains(other, targets);
        Assert.DoesNotContain(notOptedIn, targets);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeskManager.GetAsync("/api/v1/automation/webhook-targets")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigAdmin.GetAsync("/api/v1/automation/webhook-targets")).StatusCode);

        var type = $"act_{Guid.NewGuid():N}"[..30];
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Acted on", parentKey = "incident" })).StatusCode);
        object Rule(string key, Guid webhookId) => new
        {
            key,
            name = "Acknowledge and tell ops",
            typeKey = type,
            triggers = OnCreated,
            actions = new object[]
            {
                new { kind = "AddNote", visibility = "Public", body = JsonNode.Parse("""{"cat": ["We have your request: ", {"var": "title"}]}""") },
                new { kind = "Notify", recipients = new[] { "Requester" }, message = "An engineer will be in touch within the hour." },
                new { kind = "CallWebhook", webhookId },
            },
        };

        // A webhook its owner didn't opt in can't be called.
        var refused = await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule("call_unsubscribed", notOptedIn));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("actions[2].webhookId", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var created = await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule("acknowledge", target));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        var item = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Laptop screen cracked" });
        Assert.Equal(HttpStatusCode.Created, item.StatusCode);
        var itemId = (await item.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id;
        await DrainAsync();
        await Worker.DeliverBatchAsync(Ct);

        // The note is public, written by the rule, and the requester sees it.
        var note = Assert.Single((await Alice.GetJsonAsync<NotePage>($"/api/v1/work-items/{itemId}/notes")).Items);
        Assert.Equal("We have your request: Laptop screen cracked", note.Body);
        Assert.Equal(TimelineActorKind.Automation, note.Author.Kind);

        // The requester hears from the rule in the app.
        var notices = (await Alice.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items.Where(n => n.WorkItemId == itemId).ToList();
        var notice = Assert.Single(notices, n => n.Kind == NotificationKind.Automation);
        Assert.Equal("An engineer will be in touch within the hour.", notice.Excerpt);
        Assert.Contains("Acknowledge and tell ops", notice.Summary, StringComparison.Ordinal);

        // Only the named webhook is called, with a thin event naming the rule.
        var call = Assert.Single(_receiver.RequestsTo(targetUrl));
        var body = JsonNode.Parse(call)!;
        Assert.Equal(AutomationWebhook, body["type"]!.GetValue<string>());
        Assert.Equal($"workitems/{itemId:D}", body["subject"]!.GetValue<string>());
        Assert.Equal("acknowledge", body["data"]!["automationRule"]!.GetValue<string>());
        Assert.Null(body["data"]!["webhookId"]);
        Assert.DoesNotContain("Laptop screen cracked", call, StringComparison.Ordinal);
        Assert.Empty(_receiver.RequestsTo(otherUrl));

        // The call isn't in the public event feed: it was meant for one webhook.
        _time.Advance(TimeSpan.FromMinutes(1));
        await using var scope = _factory!.Services.CreateAsyncScope();
        var feed = scope.ServiceProvider.GetRequiredService<EventFeedService>();
        var types = new List<string>();
        long? cursor = null;
        for (var page = 0; page < 100; page++)
        {
            var read = (await feed.ReadAsync(cursor, 100, null, Ct)).Value!;
            types.AddRange(read.Events.Select(e => e.Type));
            cursor = read.Cursor;
            if (!read.HasMore)
            {
                break;
            }
        }

        Assert.Contains("workitem.created", types);
        Assert.DoesNotContain(AutomationWebhook, types);
    }

    [Fact]
    public async Task Calls_stop_when_the_owner_unsubscribes_and_repeated_notes_are_added_once()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, ["events.read"]);
        var url = UniqueUrl();
        var webhook = await CreateWebhookAsync(clientId, url, AutomationOnly);
        await GrantAutomationAdminAsync();
        var type = $"uns_{Guid.NewGuid():N}"[..30];
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Unsubscribed", parentKey = "incident" })).StatusCode);
        var rule = await AutomationAdmin.PostAsync("/api/v1/automation/rules", new
        {
            key = $"call_{Guid.NewGuid():N}"[..20],
            name = "Call",
            typeKey = type,
            triggers = OnCreated,
            actions = new object[] { new { kind = "CallWebhook", webhookId = webhook } },
        });
        Assert.Equal(HttpStatusCode.Created, rule.StatusCode);
        var item = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Queued call" });
        var itemId = (await item.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id;
        await DrainAsync();

        // The owner drops automation.webhook while the call is still queued: it's abandoned, not sent.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>();
            var subscription = await db.Webhooks.SingleAsync(w => w.Id == webhook, Ct);
            subscription.Update(subscription.Name, subscription.Url, OnCreated, null, isEnabled: true, _time.GetUtcNow());
            await db.SaveChangesAsync(Ct);
        }

        await Worker.DeliverBatchAsync(Ct);
        Assert.Empty(_receiver.RequestsTo(url));
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var delivery = await scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>().WebhookDeliveries.AsNoTracking().SingleAsync(d => d.SubscriptionId == webhook, Ct);
            Assert.Equal(WebhookDeliveryStatus.DeadLettered, delivery.Status);
        }

        // An AddNote retried with the same note id (after a crash between the note and the run's progress) adds one note.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var automation = scope.ServiceProvider.GetRequiredService<IWorkItemAutomation>();
            var noteId = Guid.CreateVersion7();
            var cause = new EventCause("call", 1);
            Assert.True((await automation.AddNoteAsync(itemId, noteId, "Only once", "Internal", cause, Ct)).Succeeded);
            Assert.True((await automation.AddNoteAsync(itemId, noteId, "Only once", "Internal", cause, Ct)).Succeeded);
            Assert.False((await automation.AddNoteAsync(itemId, Guid.CreateVersion7(), "x", "1", cause, Ct)).Succeeded);
        }

        Assert.Single((await DeskManager.GetJsonAsync<NotePage>($"/api/v1/work-items/{itemId}/notes")).Items);
    }

    /// <summary>Stands in for receivers on the internet and records request bodies per URL.</summary>
    private sealed class Receiver : HttpMessageHandler
    {
        private readonly ConcurrentQueue<(string Url, string Body)> _requests = new();

        public List<string> RequestsTo(string url) => [.. _requests.Where(r => r.Url == url).Select(r => r.Body)];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            _requests.Enqueue((request.RequestUri?.AbsoluteUri ?? string.Empty, body));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
