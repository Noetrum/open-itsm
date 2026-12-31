using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Modules.Audit;
using Noetrum.Modules.EmailIntake;
using Noetrum.Modules.EmailIntake.Api;
using Noetrum.Modules.EmailIntake.Application;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Modules.EmailIntake.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Email to ticket end to end, with fake mailboxes in place of Microsoft Graph and IMAP.</summary>
public sealed class EmailIntakeTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Desk = "desk@noetrum.test";
    private readonly PostgresFixture _postgres;
    private readonly FakeMailbox _mailbox = new();
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public EmailIntakeTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("EmailIntake:Enabled", "true")
            .WithSetting("EmailIntake:MaxMessagesPerSenderPerHour", "2")
            .WithSetting("EmailIntake:AllowedSenderDomains:0", "contoso.test")
            .WithSetting("EmailIntake:SenderVerification:UseTopmostHeader", "true")
            .WithSetting("EmailIntake:Mailboxes:0:Key", "desk")
            .WithSetting("EmailIntake:Mailboxes:0:Address", Desk)
            .WithSetting("EmailIntake:Mailboxes:0:Graph:TenantId", "tenant")
            .WithSetting("EmailIntake:Mailboxes:0:Graph:ClientId", "client")
            .WithSetting("EmailIntake:Mailboxes:0:Graph:ClientSecret", "not-used")
            .WithSetting("EmailIntake:Mailboxes:1:Key", "plant")
            .WithSetting("EmailIntake:Mailboxes:1:Address", "plant@noetrum.test")
            .WithSetting("EmailIntake:Mailboxes:1:Imap:Host", "imap.noetrum.test")
            .WithSetting("EmailIntake:Mailboxes:1:Imap:Username", "plant")
            .WithSetting("EmailIntake:Mailboxes:1:Imap:Password", "not-used")
            .WithSetting("EmailIntake:Mailboxes:1:SenderVerification:AuthServId", "mx.noetrum.test")
            .WithServices(services =>
            {
                services.RemoveAll<IMailboxClient>();
                services.AddSingleton<IMailboxClient>(_mailbox);

                // Lookups for "boom" addresses throw, standing in for any message that can't be processed.
                var contacts = services.Last(d => d.ServiceType == typeof(IContactDirectory));
                services.Remove(contacts);
                services.AddScoped<IContactDirectory>(sp => new ExplodingContacts((IContactDirectory)contacts.ImplementationFactory!(sp)));
            });
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private async Task<(ApiClient Client, Guid Id, string Email)> PersonAsync(string name, string? email = null, bool verified = true)
    {
        var subject = $"{name}-{Guid.NewGuid():N}"[..14];
        email ??= $"{subject}@contoso.test";
        var client = new ApiClient(_http!, subject, claims: $"email={email};email_verified={(verified ? "true" : "false")}");
        return (client, await client.PersonIdAsync(), email);
    }

    private static MailboxMessage Mail(string from, string subject, string body, params (string Name, string Value)[] extraHeaders)
    {
        var domain = from[(from.IndexOf('@', StringComparison.Ordinal) + 1)..];
        List<KeyValuePair<string, string>> headers = [KeyValuePair.Create("Authentication-Results", $"spf=pass; dmarc=pass action=none header.from={domain}")];
        headers.AddRange(extraHeaders.Select(h => KeyValuePair.Create(h.Name, h.Value)));
        return new MailboxMessage($"AAMk-{Guid.NewGuid():N}", $"<{Guid.NewGuid():N}@{domain}>", from, subject, body, headers, DateTimeOffset.UtcNow);
    }

    private async Task<int> PollAsync() => await _factory!.Services.GetRequiredService<EmailIntakeWorker>().PollAsync(Ct);

    private async Task<InboundMessage> RecordAsync(MailboxMessage message, string mailbox = "desk")
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailIntakeDbContext>();
        var key = IntakeRules.MessageKey(message);
        return await db.Messages.AsNoTracking().SingleAsync(m => m.MailboxKey == mailbox && m.MessageKey == key, Ct);
    }

    [Fact]
    public async Task Files_sent_along_are_kept_with_the_item()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("fay");
        byte[] logo = [1, 1, 1];
        var first = Mail(pat.Email, "Screen flickers", "See the photo.");
        _mailbox.Files[first.ProviderId] = [new("photo.jpg", [1, 2, 3]), new("logo.png", logo), new("fix.exe", [4]), new("video.mov", null)];
        _mailbox.Deliver(first);
        await PollAsync();

        var record = await RecordAsync(first);
        Assert.Equal(IntakeOutcome.Created, record.Outcome);
        Assert.Contains("fix.exe", record.Reason, StringComparison.Ordinal);
        Assert.Contains("video.mov (too large)", record.Reason, StringComparison.Ordinal);
        var url = $"/api/v1/work-items/{record.WorkItemId}/attachments";
        var files = await pat.Client.GetJsonAsync<List<AttachmentDto>>(url);
        Assert.Equal(["logo.png", "photo.jpg"], files.Select(f => f.FileName).Order());
        Assert.All(files, f => Assert.Equal((NoteVisibility.Public, pat.Id), (f.Visibility, f.UploadedBy.PersonId!.Value)));

        // A reply brings the same logo again, which isn't kept twice.
        var item = await pat.Client.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{record.WorkItemId}");
        var reply = Mail(pat.Email, $"RE: [{item.Number}] Screen flickers", "One more.");
        _mailbox.Files[reply.ProviderId] = [new("image001.png", logo), new("log.txt", [9])];
        _mailbox.Deliver(reply);
        await PollAsync();
        Assert.Equal((IntakeOutcome.Replied, null), ((await RecordAsync(reply)).Outcome, (await RecordAsync(reply)).Reason));
        Assert.Equal(["log.txt", "logo.png", "photo.jpg"], (await pat.Client.GetJsonAsync<List<AttachmentDto>>(url)).Select(f => f.FileName).Order());

        // Nothing is downloaded for people who may not raise items.
        var stranger = Mail("nobody@contoso.test", "Open this", "x");
        _mailbox.Files[stranger.ProviderId] = [new("a.txt", [1])];
        _mailbox.Deliver(stranger);
        await PollAsync();
        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(stranger)).Outcome);
        Assert.DoesNotContain(stranger.ProviderId, _mailbox.FilesAskedFor);
    }

    [Fact]
    public async Task Verified_senders_raise_items_and_reply_to_their_own()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var sam = await PersonAsync("sam");

        var first = Mail(pat.Email, "Printer on floor 3 is jammed", "It shows error E5.\n\nPat");
        _mailbox.Deliver(first);
        Assert.Equal(1, await PollAsync());
        Assert.Contains(first.ProviderId, _mailbox.Read);

        var record = await RecordAsync(first);
        Assert.Equal(IntakeOutcome.Created, record.Outcome);
        var item = await pat.Client.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{record.WorkItemId}");
        Assert.Equal(("Printer on floor 3 is jammed", "It shows error E5.\n\nPat", pat.Id, pat.Id), (item.Title, item.Description, item.Requester.Id, item.CreatedBy.Id));

        // The audit trail says the change came by email, and which intake record it was.
        var created = (await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=servicedesk.work_item&entityId={item.Id}")).Items.Single();
        Assert.Equal(("email:desk", record.MessageKey), (created.Via, created.ViaReference));

        // A reply quoting the earlier thread adds only the new text, as a public note by the requester.
        var reply = Mail(pat.Email, $"RE: [{item.Number}] Printer on floor 3 is jammed", "Still jammed after a restart.\n\nOn Mon, someone wrote:\n> old text");
        _mailbox.Deliver(reply);
        await PollAsync();
        Assert.Equal((IntakeOutcome.Replied, item.Id), ((await RecordAsync(reply)).Outcome, (await RecordAsync(reply)).WorkItemId));
        var note = Assert.Single((await DeskManager.GetJsonAsync<NotePage>($"/api/v1/work-items/{item.Id}/notes")).Items);
        Assert.Equal(("Still jammed after a restart.", NoteVisibility.Public), (note.Body, note.Visibility));

        // Someone else naming Pat's item gets a new item of their own; nothing is added to Pat's.
        var hijack = Mail(sam.Email, $"[{item.Number}] please close this", "x");
        _mailbox.Deliver(hijack);
        await PollAsync();
        var samsRecord = await RecordAsync(hijack);
        Assert.Equal(IntakeOutcome.Created, samsRecord.Outcome);
        Assert.NotEqual(item.Id, samsRecord.WorkItemId);
        Assert.Single((await DeskManager.GetJsonAsync<NotePage>($"/api/v1/work-items/{item.Id}/notes")).Items);

        // ServiceDesk enforces requester-only replies itself too, whatever the caller checked.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var intake = scope.ServiceProvider.GetRequiredService<IWorkItemIntake>();
            var refused = await intake.AddReplyAsync(item.Id, new IntakeSender(sam.Id, "sam"), "Close it", Guid.CreateVersion7(), Ct);
            Assert.False(refused.Succeeded);
        }

        // Reading the same message again (e.g. marking it read failed) changes nothing.
        _mailbox.Deliver(first);
        _mailbox.Deliver(reply);
        Assert.Equal(2, await PollAsync());
        Assert.Single((await DeskManager.GetJsonAsync<NotePage>($"/api/v1/work-items/{item.Id}/notes")).Items);
        var mine = Uri.EscapeDataString($$"""{"==": [{"var": "requesterId"}, "{{pat.Id}}"]}""");
        Assert.Single((await pat.Client.GetJsonAsync<WorkItemPage>($"/api/v1/work-items?filter={mine}")).Items);
    }

    [Fact]
    public async Task Unverified_unknown_ambiguous_and_automatic_mail_is_refused()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var shared = $"shared-{Guid.NewGuid():N}"[..14] + "@contoso.test";
        await PersonAsync("twin1", shared);
        await PersonAsync("twin2", shared);
        var unverified = await PersonAsync("unv", verified: false);

        var forged = Mail(pat.Email, "Forged", "x") with
        {
            Headers = [KeyValuePair.Create("Authentication-Results", "spf=fail; dmarc=fail header.from=contoso.test")],
        };
        var stranger = Mail($"nobody-{Guid.NewGuid():N}@contoso.test", "Hello", "x");
        var ambiguous = Mail(shared, "Which one am I", "x");
        var autoReply = Mail(pat.Email, "Out of office", "Away", ("Auto-Submitted", "auto-replied"));
        var fromDesk = Mail(Desk, "Notification", "x");
        var notVerified = Mail(unverified.Email, "Trust me", "x");
        foreach (var message in new[] { forged, stranger, ambiguous, autoReply, fromDesk, notVerified })
        {
            _mailbox.Deliver(message);
        }

        Assert.Equal(6, await PollAsync());
        var refusedUnverified = await RecordAsync(notVerified);
        Assert.Equal(IntakeOutcome.Rejected, refusedUnverified.Outcome);
        Assert.Contains("hasn't verified", refusedUnverified.Reason, StringComparison.Ordinal);

        // Deployments whose provider never sends email_verified (Entra ID) can opt in to trusting addresses.
        await using (var trusting = IntegrationFactory.Create(_postgres.ConnectionString!).WithSetting("People:TrustUnverifiedEmail", "true"))
        {
            await using var scope = trusting.Services.CreateAsyncScope();
            var match = Assert.Single(await scope.ServiceProvider.GetRequiredService<IContactDirectory>().FindActivePeopleByEmailAsync(unverified.Email, Ct));
            Assert.True(match.Verified);
        }

        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(forged)).Outcome);
        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(stranger)).Outcome);
        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(ambiguous)).Outcome);
        Assert.Equal(IntakeOutcome.Ignored, (await RecordAsync(autoReply)).Outcome);
        Assert.Equal(IntakeOutcome.Ignored, (await RecordAsync(fromDesk)).Outcome);
        Assert.All(new[] { forged, stranger, ambiguous, autoReply, fromDesk }, m => Assert.Contains(m.ProviderId, _mailbox.Read));
        var mine = Uri.EscapeDataString($$"""{"==": [{"var": "requesterId"}, "{{pat.Id}}"]}""");
        Assert.Empty((await pat.Client.GetJsonAsync<WorkItemPage>($"/api/v1/work-items?filter={mine}")).Items);
    }

    [Fact]
    public async Task Each_mailbox_verifies_senders_its_own_way()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");

        // The first mailbox trusts the topmost header. In the second, whose server signs its headers, anyone could have written it.
        var forged = Mail(pat.Email, "Forged", "x");
        var genuine = Mail(pat.Email, "Genuine", "x") with
        {
            Headers = [KeyValuePair.Create("Authentication-Results", "mx.noetrum.test; dmarc=pass header.from=contoso.test")],
        };
        _mailbox.Deliver(forged, "plant");
        _mailbox.Deliver(genuine, "plant");
        Assert.Equal(2, await PollAsync());

        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(forged, "plant")).Outcome);
        Assert.Equal(IntakeOutcome.Created, (await RecordAsync(genuine, "plant")).Outcome);
    }

    [Fact]
    public async Task The_host_reads_mailboxes_with_the_client_their_settings_call_for()
    {
        _postgres.SkipIfUnavailable();
        await using var factory = IntegrationFactory.Create(_postgres.ConnectionString!);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.IsType<MailboxClientSelector>(scope.ServiceProvider.GetRequiredService<IMailboxClient>());
    }

    [Fact]
    public async Task Senders_are_limited_to_a_few_new_items_an_hour()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var messages = Enumerable.Range(1, 3).Select(i => Mail(pat.Email, $"Issue {i}", "x")).ToList();
        messages.ForEach(_mailbox.Deliver);

        await PollAsync();

        Assert.Equal([IntakeOutcome.Created, IntakeOutcome.Created, IntakeOutcome.Ignored], await Task.WhenAll(messages.Select(async m => (await RecordAsync(m)).Outcome)));
    }

    [Fact]
    public async Task Replies_to_closed_items_raise_a_new_item_and_other_domains_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var first = Mail(pat.Email, "Old problem", "x");
        _mailbox.Deliver(first);
        await PollAsync();
        var itemId = (await RecordAsync(first)).WorkItemId!.Value;
        foreach (var status in new[] { "resolved", "closed" })
        {
            var current = await DeskManager.GetAsync($"/api/v1/work-items/{itemId}");
            var patched = await DeskManager.PatchAsync($"/api/v1/work-items/{itemId}", $$"""{"status":"{{status}}","resolutionCode":"solved_permanently"}""", current.Headers.ETag!.Tag);
            Assert.True(patched.IsSuccessStatusCode, await patched.Content.ReadAsStringAsync(Ct));
        }

        var item = await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{itemId}");
        var lateReply = Mail(pat.Email, $"RE: [{item.Number}] Old problem", "It came back.");
        _mailbox.Deliver(lateReply);
        await PollAsync();
        var record = await RecordAsync(lateReply);
        Assert.Equal(IntakeOutcome.Created, record.Outcome);
        Assert.NotEqual(itemId, record.WorkItemId);
        Assert.Empty((await DeskManager.GetJsonAsync<NotePage>($"/api/v1/work-items/{itemId}/notes")).Items);

        // A verified person whose domain isn't allowed (their identity provider may not own that address).
        var outsider = await PersonAsync("out", $"out-{Guid.NewGuid():N}@fabrikam.test");
        var outside = Mail(outsider.Email, "Hello", "x");
        _mailbox.Deliver(outside);
        await PollAsync();
        Assert.Equal(IntakeOutcome.Rejected, (await RecordAsync(outside)).Outcome);
    }

    [Fact]
    public async Task A_message_that_keeps_failing_is_set_aside_without_blocking_the_rest()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var poison = Mail($"boom-{Guid.NewGuid():N}@contoso.test", "Breaks things", "x");
        var awkward = Mail(pat.Email, new string('s', 198) + "\uD83D\uDE00 tail", "Body with \0 NUL and \uD83D lone surrogate");

        for (var poll = 1; poll <= EmailIntakeWorker.MaxAttempts; poll++)
        {
            _mailbox.Deliver(poison);
            if (poll == 1)
            {
                _mailbox.Deliver(awkward);
            }

            await PollAsync();
            Assert.Equal(poll == EmailIntakeWorker.MaxAttempts, _mailbox.Read.Contains(poison.ProviderId));
        }

        Assert.Equal(IntakeOutcome.Failed, (await RecordAsync(poison)).Outcome);

        // Content that can't be stored as is (emoji at the cut, NUL, lone surrogate) is cleaned, not fatal.
        var record = await RecordAsync(awkward);
        Assert.Equal(IntakeOutcome.Created, record.Outcome);
        var item = await pat.Client.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{record.WorkItemId}");
        Assert.Equal(new string('s', 198) + "…", item.Title);
        Assert.Equal("Body with  NUL and  lone surrogate", item.Description);
    }

    [Fact]
    public async Task Auditors_read_the_intake_log_and_desk_managers_cannot()
    {
        _postgres.SkipIfUnavailable();
        var pat = await PersonAsync("pat");
        var token = Guid.NewGuid().ToString("N")[..8];
        var created = Mail(pat.Email, $"Created {token}", "x");
        var rejected = Mail($"stranger-{token}@contoso.test", $"Rejected {token}", "x");
        _mailbox.Deliver(created);
        _mailbox.Deliver(rejected);
        await PollAsync();

        var page = await Auditor.GetJsonAsync<IntakeMessagePage>("/api/v1/email-intake/messages?mailbox=desk&outcome=Rejected&limit=200");
        var entry = Assert.Single(page.Items, m => m.Subject == $"Rejected {token}");
        Assert.Equal(($"stranger-{token}@contoso.test", IntakeOutcome.Rejected, (Guid?)null), (entry.Sender, entry.Outcome, entry.WorkItemId));
        Assert.NotNull(entry.Reason);
        Assert.DoesNotContain(page.Items, m => m.Subject == $"Created {token}");

        var all = await Auditor.GetJsonAsync<IntakeMessagePage>("/api/v1/email-intake/messages?limit=1");
        Assert.Single(all.Items);
        Assert.NotNull(all.NextBefore);
        var next = await Auditor.GetJsonAsync<IntakeMessagePage>($"/api/v1/email-intake/messages?limit=1&before={all.NextBefore}");
        Assert.True(next.Items[0].Id.CompareTo(all.Items[0].Id) < 0);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await Auditor.GetAsync("/api/v1/email-intake/messages?limit=0")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await DeskManager.GetAsync("/api/v1/email-intake/messages")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await pat.Client.GetAsync("/api/v1/email-intake/messages")).StatusCode);
    }

    private sealed class ExplodingContacts(IContactDirectory inner) : IContactDirectory
    {
        public Task<IReadOnlyDictionary<Guid, ContactInfo>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            inner.GetContactsAsync(ids, cancellationToken);

        public Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(Guid groupId, int limit, CancellationToken cancellationToken) =>
            inner.GetActiveMemberIdsAsync(groupId, limit, cancellationToken);

        public Task<IReadOnlyList<EmailMatch>> FindActivePeopleByEmailAsync(string email, CancellationToken cancellationToken) =>
            email.StartsWith("boom-", StringComparison.Ordinal)
                ? throw new InvalidDataException("Simulated processing failure.")
                : inner.FindActivePeopleByEmailAsync(email, cancellationToken);
    }

    private sealed class FakeMailbox : IMailboxClient
    {
        private readonly ConcurrentDictionary<string, ConcurrentQueue<MailboxMessage>> _unread = new(StringComparer.Ordinal);

        public ConcurrentBag<string> Read { get; } = [];

        public void Deliver(MailboxMessage message) => Deliver(message, "desk");

        public void Deliver(MailboxMessage message, string mailbox) => Unread(mailbox).Enqueue(message);

        public Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken)
        {
            var batch = new List<MailboxMessage>();
            while (batch.Count < max && Unread(mailbox.Key).TryDequeue(out var message))
            {
                batch.Add(message);
            }

            return Task.FromResult<IReadOnlyList<MailboxMessage>>(batch);
        }

        /// <summary>The files of each message, by its id.</summary>
        public ConcurrentDictionary<string, List<MailboxFile>> Files { get; } = new(StringComparer.Ordinal);

        public ConcurrentBag<string> FilesAskedFor { get; } = [];

        public async IAsyncEnumerable<MailboxFile> ReadFilesAsync(
            MailboxOptions mailbox, string providerId, int maxBytes, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            FilesAskedFor.Add(providerId);
            foreach (var file in Files.GetValueOrDefault(providerId, []))
            {
                await Task.Yield();
                yield return file;
            }
        }

        public Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken)
        {
            Read.Add(providerId);
            return Task.CompletedTask;
        }

        private ConcurrentQueue<MailboxMessage> Unread(string mailbox) => _unread.GetOrAdd(mailbox, _ => new());
    }
}
