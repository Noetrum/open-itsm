using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Notifications from work item events, in the app and by email (to a fake sender), against real Postgres.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class NotificationsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private static readonly string[] MuteReceived = ["Received"];
    private static readonly string[] UnknownKind = ["NoSuchKind"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeEmailSender _mail = new();

    public NotificationsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Notifications:Email:Enabled", "true")
            .WithSetting("Notifications:Email:AppBaseUrl", "https://itsm.example.test/")
            .WithSetting("Notifications:Email:From", "Noetrum <itsm@example.test>")
            .WithSetting("Notifications:Email:Smtp:Host", "smtp.example.test")
            .WithSetting("Notifications:Email:MaxAttempts", "2")
            .WithServices(services => services.AddSingleton<IEmailSender>(_mail));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static string Unique(string name) => $"{name}-{Guid.NewGuid():N}"[..16];

    private ApiClient Person(string subject, string? groups = null) => new(_http!, subject, groups, claims: $"name={subject};email={subject}@example.test");

    private async Task DrainAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 50; i++)
        {
            if (await dispatcher.DispatchBatchAsync(Ct) == 0)
            {
                return;
            }
        }

        Assert.Fail("The outbox never drained.");
    }

    private async Task SendEmailsAsync()
    {
        var worker = _factory!.Services.GetRequiredService<EmailDeliveryWorker>();
        while (await worker.DeliverBatchAsync(Ct) > 0)
        {
        }
    }

    private async Task<(Guid Id, string ExternalId)> CreateLinkedGroupAsync()
    {
        var key = Unique("team");
        var response = await Root.PostAsync("/api/v1/groups", new { key, name = "Network", externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>(), $"idp-{key}");
    }

    private static async Task<NotificationPage> InboxAsync(ApiClient who) => await who.GetJsonAsync<NotificationPage>("/api/v1/me/notifications");

    [Fact]
    public async Task People_hear_about_their_items_in_the_app_and_by_email()
    {
        _postgres.SkipIfUnavailable();
        var requesterSubject = Unique("req");
        var requester = Person(requesterSubject);
        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var agentA = Person(Unique("agent"), $"itsm-agents,{groupExternalId}");
        var agentB = Person(Unique("agent"), $"itsm-agents,{groupExternalId}");
        var agentAId = await agentA.PersonIdAsync();
        await agentB.PersonIdAsync();

        var created = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "VPN drops", requesterId = await requester.PersonIdAsync(), assignmentGroupId = groupId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        await DrainAsync();

        var received = Assert.Single((await InboxAsync(requester)).Items);
        Assert.Equal(NotificationKind.Received, received.Kind);
        Assert.Equal(item.Number, received.WorkItemNumber);
        Assert.Equal(NotificationKind.AssignedToGroup, Assert.Single((await InboxAsync(agentA)).Items).Kind);
        Assert.Equal(NotificationKind.AssignedToGroup, Assert.Single((await InboxAsync(agentB)).Items).Kind);

        // Agent A takes it; the manager adds an internal note and A a public one. B isn't told about A's own action
        // and the requester sees nothing internal.
        var url = $"{WorkItems}/{item.Id}";
        var managerSubject = Unique("mgr");
        var manager = Person(managerSubject, "itsm-desk-managers");
        var taken = await agentA.PatchAsync(url, $$"""{"assigneeId":"{{agentAId}}"}""", created.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsync($"{url}/notes", new { body = "RADIUS secret mismatch", visibility = "Internal" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await agentA.PostAsync($"{url}/notes", new { body = "We found the cause.\nPlease reconnect.", visibility = "Public" })).StatusCode);
        await DrainAsync();

        var inbox = await InboxAsync(requester);
        Assert.Equal(2, inbox.UnreadCount);
        var reply = inbox.Items[0];
        Assert.Equal(NotificationKind.Replied, reply.Kind);
        Assert.Equal("We found the cause. Please reconnect.", reply.Excerpt);
        Assert.DoesNotContain(inbox.Items, n => n.Excerpt?.Contains("RADIUS", StringComparison.Ordinal) == true);

        // The assignee hears about the manager's internal note without its text, and nothing about their own notes.
        var internalNote = Assert.Single((await InboxAsync(agentA)).Items, n => n.Kind == NotificationKind.NoteAdded);
        Assert.Null(internalNote.Excerpt);
        Assert.Equal($"{managerSubject} added an internal note to {item.Number}", internalNote.Summary);

        // The requester replies; the assignee hears about it.
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync($"{url}/notes", new { body = "Works now, thanks", visibility = "Public" })).StatusCode);
        await DrainAsync();
        var forAgent = (await InboxAsync(agentA)).Items[0];
        Assert.Equal(NotificationKind.NoteAdded, forAgent.Kind);
        Assert.Contains(requesterSubject, forAgent.Summary, StringComparison.Ordinal);

        // Emails went out for each notification; the internal note's text never left the system.
        await SendEmailsAsync();
        var requesterMail = _mail.Sent.Where(m => m.To == $"{requesterSubject}@example.test").ToList();
        Assert.Equal(2, requesterMail.Count);
        Assert.Contains(requesterMail, m => m.Body.Contains("Please reconnect.", StringComparison.Ordinal) && m.Body.Contains($"https://itsm.example.test/work-items/{item.Id}", StringComparison.Ordinal));
        Assert.DoesNotContain(_mail.Sent, m => m.Body.Contains("RADIUS", StringComparison.Ordinal));
        Assert.All(requesterMail, m => Assert.StartsWith($"[{item.Number}]", m.Subject, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Notifications_are_private_and_can_be_marked_read()
    {
        _postgres.SkipIfUnavailable();
        var requester = Person(Unique("req"));
        var other = Person(Unique("other"));
        await other.PersonIdAsync();
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Printer" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Scanner" })).StatusCode);
        await DrainAsync();

        var mine = await InboxAsync(requester);
        Assert.Equal(2, mine.UnreadCount);
        Assert.Empty((await InboxAsync(other)).Items);

        // Someone else's notification doesn't exist for you.
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/v1/me/notifications/{mine.Items[0].Id}/read", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await requester.PostAsync($"/api/v1/me/notifications/{mine.Items[0].Id}/read", new { })).StatusCode);
        Assert.Equal(1, (await InboxAsync(requester)).UnreadCount);
        Assert.Single((await requester.GetJsonAsync<NotificationPage>("/api/v1/me/notifications?unread=true")).Items);

        Assert.Equal(HttpStatusCode.NoContent, (await requester.PostAsync("/api/v1/me/notifications/read-all", new { })).StatusCode);
        Assert.Equal(0, (await InboxAsync(requester)).UnreadCount);
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.GetAsync("/api/v1/me/notifications?limit=0")).StatusCode);
    }

    [Fact]
    public async Task Muted_kinds_arent_emailed_and_repeats_notify_once()
    {
        _postgres.SkipIfUnavailable();
        var requesterSubject = Unique("req");
        var requester = Person(requesterSubject);
        var put = await requester.PutAsync("/api/v1/me/notification-preferences", new { emailMuted = MuteReceived });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var preferences = (await put.Content.ReadFromJsonAsync<NotificationPreferencesDto>(ApiClient.Json, Ct))!;
        Assert.Equal([NotificationKind.Received], preferences.EmailMuted);
        Assert.True(preferences.EmailAvailable);
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.PutAsync("/api/v1/me/notification-preferences", new { emailMuted = UnknownKind })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Monitor" })).StatusCode);
        await DrainAsync();

        // Handling the same event again (at-least-once delivery) changes nothing.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
            var handler = scope.ServiceProvider.GetServices<Noetrum.SharedKernel.Outbox.IOutboxHandler>().OfType<NotificationOutboxHandler>().Single();
            foreach (var message in outbox.OutboxMessages.Where(m => m.Type == "workitem.created").OrderByDescending(m => m.Id).Take(5).ToList())
            {
                await handler.HandleAsync(message, Ct);
            }
        }

        Assert.Single((await InboxAsync(requester)).Items);
        await SendEmailsAsync();
        Assert.DoesNotContain(_mail.Sent, m => m.To == $"{requesterSubject}@example.test");
    }

    [Fact]
    public async Task Failed_emails_wait_for_a_retry_and_refusals_are_given_up()
    {
        _postgres.SkipIfUnavailable();
        var flaky = Unique("flaky");
        var bounced = Unique("bounce");
        _mail.FailFor.TryAdd($"{flaky}@example.test", false);
        _mail.FailFor.TryAdd($"{bounced}@example.test", true);
        Assert.Equal(HttpStatusCode.Created, (await Person(flaky).PostAsync(WorkItems, new { typeKey = "incident", title = "Dock" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Person(bounced).PostAsync(WorkItems, new { typeKey = "incident", title = "Desk" })).StatusCode);
        await DrainAsync();

        // One attempt each now; the transient failure waits for its backoff, the refusal is finished.
        await SendEmailsAsync();
        Assert.Equal(1, _mail.Attempts.GetValueOrDefault($"{flaky}@example.test"));
        Assert.Equal(1, _mail.Attempts.GetValueOrDefault($"{bounced}@example.test"));

        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Noetrum.Modules.Notifications.Data.NotificationsDbContext>();
        var states = db.Emails.Where(e => e.ToAddress == $"{flaky}@example.test" || e.ToAddress == $"{bounced}@example.test")
            .Select(e => new { e.ToAddress, e.Status, e.Attempts, e.LastError })
            .ToList();
        var pending = Assert.Single(states, e => e.ToAddress.StartsWith(flaky, StringComparison.Ordinal));
        Assert.Equal((EmailStatus.Pending, 1), (pending.Status, pending.Attempts));
        Assert.Equal(EmailStatus.Failed, Assert.Single(states, e => e.ToAddress.StartsWith(bounced, StringComparison.Ordinal)).Status);
    }

    [Fact]
    public async Task Integrations_are_never_notified()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "workitems.create", "workitems.read");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var monitoring = new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId};email=monitoring@example.test");

        var created = await monitoring.PostAsync(WorkItems, new { typeKey = "incident", title = "Disk full on db01" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var requesterId = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Requester.Id;
        await DrainAsync();

        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Noetrum.Modules.Notifications.Data.NotificationsDbContext>();
        Assert.False(db.Notifications.Any(n => n.RecipientId == requesterId));
        Assert.False(db.Emails.Any(e => e.RecipientId == requesterId));
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public ConcurrentBag<OutgoingEmail> Sent { get; } = [];

        /// <summary>Addresses that fail; the value says whether the failure is permanent.</summary>
        public ConcurrentDictionary<string, bool> FailFor { get; } = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, int> Attempts { get; } = new(StringComparer.Ordinal);

        public Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            Attempts.AddOrUpdate(email.To, 1, (_, n) => n + 1);
            if (FailFor.TryGetValue(email.To, out var permanent))
            {
                throw new EmailSendException("Mailbox unavailable", permanent);
            }

            Sent.Add(email);
            return Task.CompletedTask;
        }
    }
}
