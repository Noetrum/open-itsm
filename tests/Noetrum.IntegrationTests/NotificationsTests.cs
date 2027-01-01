using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Settings.Application;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Notifications from work item events, in the app and by email (to a fake sender), against real Postgres.</summary>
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

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers", claims: "name=mia");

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
    public async Task Watchers_hear_only_what_they_may_read_and_only_while_they_may()
    {
        _postgres.SkipIfUnavailable();
        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var requester = Person(Unique("req"));
        var agentSubject = Unique("agent");
        var agent = Person(agentSubject, $"itsm-agents,{groupExternalId}");
        var agentId = await agent.PersonIdAsync();

        // This manager's role comes from their sign-in groups alone, which are in no directory group.
        var managerSubject = Unique("mgr");
        var manager = Person(managerSubject, "itsm-desk-managers");
        var created = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "VPN drops", requesterId = await requester.PersonIdAsync(), assignmentGroupId = groupId });
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var url = $"{WorkItems}/{item.Id}";
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsync($"{url}/watching")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await requester.PutAsync($"{url}/watching")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{url}/watchers/{agentId}")).StatusCode);
        await DrainAsync();
        Assert.Equal((NotificationKind.Watching, $"mia made you a watcher of {item.Number}"), Latest(await InboxAsync(agent)));

        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{url}/notes", new { body = "RADIUS secret mismatch", visibility = "Internal" })).StatusCode);
        await DrainAsync();
        Assert.Equal((NotificationKind.Watching, $"mia added an internal note to {item.Number}"), Latest(await InboxAsync(manager)));
        Assert.Equal((NotificationKind.Watching, $"mia added an internal note to {item.Number}"), Latest(await InboxAsync(agent)));
        Assert.Equal(NotificationKind.Received, Assert.Single((await InboxAsync(requester)).Items).Kind);

        var started = await DeskManager.PatchAsync(url, """{"status":"in_progress"}""", created.Headers.ETag!.Tag);
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync(Ct));
        await DrainAsync();
        Assert.Equal((NotificationKind.Watching, $"{item.Number} is now In progress"), Latest(await InboxAsync(requester)));
        await SendEmailsAsync();
        Assert.Contains(_mail.Sent, m => m.To == $"{managerSubject}@example.test" && m.Body.Contains("because you watch this ticket", StringComparison.Ordinal));

        // The agent leaves the team: they can't open the ticket any more, so they hear nothing more about it.
        var formerAgent = Person(agentSubject, "itsm-agents");
        Assert.Equal(HttpStatusCode.NotFound, (await formerAgent.GetAsync(url)).StatusCode);
        var before = (await InboxAsync(formerAgent)).Items.Count;
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{url}/notes", new { body = "Fixed.", visibility = "Public" })).StatusCode);

        // The same goes for a manager who lost the role.
        var formerManager = Person(managerSubject);
        var managerBefore = (await InboxAsync(formerManager)).Items.Count;
        await DrainAsync();
        Assert.Equal(before, (await InboxAsync(formerAgent)).Items.Count);
        Assert.Equal(managerBefore, (await InboxAsync(formerManager)).Items.Count);
        Assert.Equal(NotificationKind.Replied, (await InboxAsync(requester)).Items[0].Kind);
    }

    [Fact]
    public async Task Requesters_are_asked_to_rate_a_resolved_ticket_once()
    {
        _postgres.SkipIfUnavailable();
        var requester = Person(Unique("req"));
        var created = await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Mouse is stuck" });
        var url = $"{WorkItems}/{(await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id}";

        async Task ChangeAsync(string change)
        {
            var current = await DeskManager.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync(url, change, current.Headers.ETag!.Tag)).StatusCode);
            await DrainAsync();
        }

        await ChangeAsync("""{"status":"resolved","resolutionCode":"solved_permanently"}""");
        var asked = (await InboxAsync(requester)).Items[0];
        Assert.Equal(NotificationKind.Resolved, asked.Kind);
        Assert.Contains("How did we do?", asked.Excerpt, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await requester.PutAsync($"{url}/survey", new { score = 3 })).StatusCode);
        await ChangeAsync("""{"status":"in_progress"}""");
        await ChangeAsync("""{"status":"resolved","resolutionCode":"solved_permanently"}""");
        var again = (await InboxAsync(requester)).Items[0];
        Assert.Equal((NotificationKind.Resolved, null), (again.Kind, again.Excerpt));
    }

    [Fact]
    public async Task People_without_access_hear_public_news_only_when_someone_added_them_and_the_setting_is_on()
    {
        _postgres.SkipIfUnavailable();
        const string setting = "/api/v1/settings/watchers.allow_without_access";
        async Task AllowAsync(int value)
        {
            var current = await Root.GetJsonAsync<SystemSettingDto>(setting);
            Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, setting, new { value }, current.Etag)).StatusCode);
        }

        async Task NoteAsync(string url, string body, string visibility)
        {
            Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{url}/notes", new { body, visibility })).StatusCode);
            await DrainAsync();
        }

        var requester = Person(Unique("req"));
        var colleagueSubject = Unique("col");
        var colleague = Person(colleagueSubject);
        var colleagueId = await colleague.PersonIdAsync();
        var formerSubject = Unique("mgr");
        var created = await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Shared printer is down" });
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var url = $"{WorkItems}/{item.Id}";

        // This manager follows the ticket by their own choice, then loses the role that let them open it.
        Assert.Equal(HttpStatusCode.OK, (await Person(formerSubject, "itsm-desk-managers").PutAsync($"{url}/watching")).StatusCode);
        var former = Person(formerSubject);
        Assert.Equal(HttpStatusCode.NotFound, (await former.GetAsync(url)).StatusCode);

        await AllowAsync(1);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{url}/watchers/{colleagueId}")).StatusCode);
            await DrainAsync();
            Assert.Equal((NotificationKind.Watching, $"mia made you a watcher of {item.Number}"), Latest(await InboxAsync(colleague)));

            await NoteAsync(url, "The toner supplier is unreliable", "Internal");
            Assert.Single((await InboxAsync(colleague)).Items);

            await NoteAsync(url, "A technician comes at noon", "Public");
            Assert.Equal(2, (await InboxAsync(colleague)).Items.Count);
            Assert.Empty((await InboxAsync(former)).Items);
            await SendEmailsAsync();
            Assert.Contains(_mail.Sent, m => m.To == $"{colleagueSubject}@example.test" && m.Body.Contains("A technician comes at noon", StringComparison.Ordinal));
            Assert.DoesNotContain(_mail.Sent, m => m.To == $"{colleagueSubject}@example.test" && m.Body.Contains("toner", StringComparison.Ordinal));

            // Once someone else chooses the former manager, they hear about it too.
            var formerId = await former.PersonIdAsync();
            Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{url}/watchers/{formerId}")).StatusCode);
            await NoteAsync(url, "He is running late", "Public");
            Assert.Single((await InboxAsync(former)).Items);
            Assert.Equal(3, (await InboxAsync(colleague)).Items.Count);
        }
        finally
        {
            await AllowAsync(0);
        }

        await NoteAsync(url, "Fixed", "Public");
        Assert.Equal(3, (await InboxAsync(colleague)).Items.Count);
        Assert.Single((await InboxAsync(former)).Items);
    }

    [Fact]
    public async Task Files_added_together_are_announced_once_and_internal_ones_not_to_the_requester()
    {
        _postgres.SkipIfUnavailable();
        var requester = Person(Unique("req"));
        var created = await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Monitor flickers" });
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var url = $"{WorkItems}/{item.Id}/attachments";

        Assert.Equal(HttpStatusCode.Created, (await DeskManager.UploadAsync($"{url}?fileName=secret.txt&visibility=Internal", [1])).StatusCode);
        await DrainAsync();
        Assert.Equal(NotificationKind.Received, Assert.Single((await InboxAsync(requester)).Items).Kind);

        foreach (var name in (string[])["a.txt", "b.txt", "c.txt"])
        {
            Assert.Equal(HttpStatusCode.Created, (await DeskManager.UploadAsync($"{url}?fileName={name}&visibility=Public", [1])).StatusCode);
        }

        await DrainAsync();
        var inbox = await InboxAsync(requester);
        Assert.Equal(2, inbox.Items.Count);
        Assert.Equal((NotificationKind.FileAdded, $"mia added files to {item.Number}"), Latest(inbox));

        // Once it's read, new files are news again.
        Assert.Equal(HttpStatusCode.NoContent, (await requester.PostAsync("/api/v1/me/notifications/read-all", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.UploadAsync($"{url}?fileName=d.txt&visibility=Public", [1])).StatusCode);
        await DrainAsync();
        Assert.Equal(1, (await InboxAsync(requester)).UnreadCount);
    }

    private static (NotificationKind, string) Latest(NotificationPage inbox) => (inbox.Items[0].Kind, inbox.Items[0].Summary);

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
    public async Task People_are_notified_in_their_language()
    {
        _postgres.SkipIfUnavailable();
        const string Url = "/api/v1/me/notification-language";
        var subject = Unique("req");
        var requester = Person(subject);
        Assert.Null((await requester.GetJsonAsync<NotificationPreferencesDto>("/api/v1/me/notification-preferences")).Language);
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.PutAsync(Url, new { language = "tlh" })).StatusCode);

        // As when two tabs are opened at once, before there are any settings.
        foreach (var put in await Task.WhenAll(requester.PutAsync(Url, new { language = "de" }), requester.PutAsync(Url, new { language = "de" })))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        // Choosing emails leaves the language alone.
        Assert.Equal(HttpStatusCode.OK, (await requester.PutAsync("/api/v1/me/notification-preferences", new { emailMuted = Array.Empty<string>() })).StatusCode);
        Assert.Equal("de", (await requester.GetJsonAsync<NotificationPreferencesDto>("/api/v1/me/notification-preferences")).Language);

        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Monitor" })).StatusCode);
        await DrainAsync();
        await SendEmailsAsync();

        var received = Assert.Single((await InboxAsync(requester)).Items);
        Assert.Equal($"Ihre Anfrage {received.WorkItemNumber} ist eingegangen", received.Summary);
        var email = Assert.Single(_mail.Sent, m => m.To == $"{subject}@example.test");
        Assert.Contains("ist eingegangen", email.Subject, StringComparison.Ordinal);
        Assert.Contains("Dies ist eine automatische Nachricht von Noetrum.", email.Body, StringComparison.Ordinal);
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
