using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Notes and the timeline: who may write which notes and who sees which entries, against real Postgres.</summary>
public sealed class NotesAndTimelineTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public NotesAndTimelineTests(PostgresFixture postgres)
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

    private ApiClient Alice => new(_http!, "alice", claims: "name=Alice Example");

    private ApiClient Bob => new(_http!, "bob");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Agent(string subject, string groupExternalId) => new(_http!, subject, $"itsm-agents,{groupExternalId}", claims: $"name={subject} the agent");

    private async Task<(Guid Id, string ExternalId)> CreateLinkedGroupAsync()
    {
        var key = $"net-{Guid.NewGuid():N}"[..20];
        var response = await Root.PostAsync("/api/v1/groups", new { key, name = "Network", externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>(), $"idp-{key}");
    }

    private async Task<(WorkItemDto Item, string ETag)> CreateRoutedIncidentAsync(Guid groupId)
    {
        var response = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "VPN drops", requesterId = await Alice.PersonIdAsync(), assignmentGroupId = groupId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.Tag);
    }

    private static async Task<NoteDto> NoteAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<NoteDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Requesters_see_public_notes_and_status_changes_and_agents_see_everything()
    {
        _postgres.SkipIfUnavailable();
        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var (item, etag) = await CreateRoutedIncidentAsync(groupId);
        var nina = Agent("nina", groupExternalId);
        var url = $"{WorkItems}/{item.Id}";

        var internalNote = await NoteAsync(await nina.PostAsync($"{url}/notes", new { body = "Looks like the RADIUS server.", visibility = "Internal" }));
        Assert.Equal(NoteVisibility.Internal, internalNote.Visibility);
        Assert.Equal("nina the agent", internalNote.Author.DisplayName);
        Assert.Equal(TimelineActorKind.Person, internalNote.Author.Kind);

        var ninaId = await nina.PersonIdAsync();
        var patched = await nina.PatchAsync(url, $$"""{"status":"in_progress","priority":2,"assigneeId":"{{ninaId}}"}""", etag);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var publicNote = await NoteAsync(await nina.PostAsync($"{url}/notes", new { body = "  We're on it.  ", visibility = "Public" }));
        Assert.Equal("We're on it.", publicNote.Body);

        // Adding notes doesn't change the item, so an agent's pending edit still applies.
        var afterNotes = await nina.GetAsync(url);
        Assert.Equal(patched.Headers.ETag?.Tag, afterNotes.Headers.ETag?.Tag);

        // The requester sees creation, the status change and the public note; nothing internal.
        var mine = await Alice.GetJsonAsync<TimelinePage>($"{url}/timeline");
        Assert.Equal([TimelineEntryKind.Note, TimelineEntryKind.Changed, TimelineEntryKind.Created], mine.Items.Select(e => e.Kind));
        Assert.Equal(publicNote.Id, mine.Items[0].Note?.Id);
        var statusChange = Assert.Single(mine.Items[1].Changes);
        Assert.Equal("status", statusChange.Field);
        Assert.Equal("In progress", statusChange.NewDisplay);
        Assert.Equal("nina the agent", mine.Items[1].Actor.DisplayName);
        Assert.Empty(mine.Items[2].Changes);
        Assert.Equal(publicNote.Id, Assert.Single((await Alice.GetJsonAsync<NotePage>($"{url}/notes")).Items).Id);

        // The agent sees the internal note and every field change, with names for people and statuses.
        var full = await nina.GetJsonAsync<TimelinePage>($"{url}/timeline");
        Assert.Equal([TimelineEntryKind.Note, TimelineEntryKind.Changed, TimelineEntryKind.Note, TimelineEntryKind.Created], full.Items.Select(e => e.Kind));
        Assert.Equal(internalNote.Id, full.Items[2].Note?.Id);
        var fields = full.Items[1].Changes.ToDictionary(c => c.Field);
        Assert.Equal(["assigneeId", "priority", "status"], fields.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("nina the agent", fields["assigneeId"].NewDisplay);
        Assert.Equal(2, fields["priority"].New!.GetValue<int>());
        Assert.Contains(full.Items[3].Changes, c => c is { Field: "assignmentGroupId", NewDisplay: "Network" });
        Assert.DoesNotContain(full.Items.SelectMany(e => e.Changes), c => c.Field == "stateCategory");
        Assert.Equal(2, (await nina.GetJsonAsync<NotePage>($"{url}/notes")).Items.Count);

        // Either half on its own pages like the whole, and shows a requester no more than the whole does.
        Assert.Equal([publicNote.Id, internalNote.Id], (await nina.GetJsonAsync<TimelinePage>($"{url}/timeline?show=Notes")).Items.Select(e => e.Id));
        var newestChange = await nina.GetJsonAsync<TimelinePage>($"{url}/timeline?show=Changes&limit=1");
        Assert.Equal(TimelineEntryKind.Changed, Assert.Single(newestChange.Items).Kind);
        var oldestChange = await nina.GetJsonAsync<TimelinePage>($"{url}/timeline?show=Changes&limit=1&before={newestChange.NextBefore}");
        Assert.Equal(TimelineEntryKind.Created, Assert.Single(oldestChange.Items).Kind);
        Assert.Null(oldestChange.NextBefore);
        Assert.Equal(publicNote.Id, Assert.Single((await Alice.GetJsonAsync<TimelinePage>($"{url}/timeline?show=Notes")).Items).Id);
        Assert.Equal("status", Assert.Single((await Alice.GetJsonAsync<TimelinePage>($"{url}/timeline?show=Changes")).Items.SelectMany(e => e.Changes)).Field);

        // Auditors read internal notes but can't write any.
        Assert.Equal(4, (await Auditor.GetJsonAsync<TimelinePage>($"{url}/timeline")).Items.Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await Auditor.PostAsync($"{url}/notes", new { body = "x", visibility = "Public" })).StatusCode);
    }

    [Fact]
    public async Task Requesters_reply_publicly_and_strangers_find_nothing()
    {
        _postgres.SkipIfUnavailable();
        var (groupId, _) = await CreateLinkedGroupAsync();
        var (item, _) = await CreateRoutedIncidentAsync(groupId);
        var url = $"{WorkItems}/{item.Id}";

        var reply = await NoteAsync(await Alice.PostAsync($"{url}/notes", new { body = "It dropped again at 9:05.", visibility = "Public" }));
        Assert.Equal("Alice Example", reply.Author.DisplayName);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync($"{url}/notes", new { body = "Sneaky", visibility = "Internal" })).StatusCode);

        // Bob can't read the item, so it doesn't exist for him.
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.PostAsync($"{url}/notes", new { body = "x", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync($"{url}/timeline")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync($"{url}/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync($"{WorkItems}/{Guid.NewGuid()}/timeline")).StatusCode);
    }

    [Fact]
    public async Task Notes_are_validated()
    {
        _postgres.SkipIfUnavailable();
        var item = (await (await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Mouse" })).Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var url = $"{WorkItems}/{item.Id}/notes";

        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(url, new { body = "No visibility" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(url, new { body = "   ", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(url, new { body = new string('x', Note.BodyMaxLength + 1), visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync($"{url}?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync($"{WorkItems}/{item.Id}/timeline?limit=201")).StatusCode);
        Assert.Empty((await Alice.GetJsonAsync<NotePage>(url)).Items);
    }

    [Fact]
    public async Task The_timeline_pages_through_notes_and_changes_without_gaps()
    {
        _postgres.SkipIfUnavailable();
        var created = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Paging" });
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var etag = created.Headers.ETag!.Tag;
        var url = $"{WorkItems}/{item.Id}";
        for (var i = 1; i <= 3; i++)
        {
            await NoteAsync(await DeskManager.PostAsync($"{url}/notes", new { body = $"Note {i}", visibility = i % 2 == 0 ? "Internal" : "Public" }));
            var patched = await DeskManager.PatchAsync(url, $$"""{"priority":{{i}}}""", etag);
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
            etag = patched.Headers.ETag!.Tag;
        }

        var seen = new List<Guid>();
        Guid? before = null;
        do
        {
            var page = await DeskManager.GetJsonAsync<TimelinePage>($"{url}/timeline?limit=2{(before is { } b ? $"&before={b}" : string.Empty)}");
            Assert.True(page.Items.Count <= 2);
            seen.AddRange(page.Items.Select(e => e.Id));
            before = page.NextBefore;
        }
        while (before is not null);

        var all = await DeskManager.GetJsonAsync<TimelinePage>($"{url}/timeline");
        Assert.Equal(7, all.Items.Count);
        Assert.Equal(all.Items.Select(e => e.Id), seen);
        Assert.Equal(seen.OrderDescending(), seen);
    }

    [Fact]
    public async Task Adding_a_note_records_an_event_without_its_text()
    {
        _postgres.SkipIfUnavailable();
        var item = (await (await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Keyboard" })).Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var note = await NoteAsync(await Alice.PostAsync($"{WorkItems}/{item.Id}/notes", new { body = "Secret detail 12345", visibility = "Public" }));

        await using var scope = _factory!.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var payloads = await outbox.OutboxMessages.AsNoTracking()
            .Where(m => m.Type == "workitem.note_added")
            .Select(m => m.Payload)
            .ToListAsync(Ct);

        var payload = Assert.Single(payloads.Select(p => JsonNode.Parse(p)!.AsObject()), p => p["noteId"]!.GetValue<Guid>() == note.Id);
        Assert.Equal(item.Id, payload["id"]!.GetValue<Guid>());
        Assert.Equal("Public", payload["visibility"]!.GetValue<string>());
        Assert.DoesNotContain("Secret detail", payload.ToJsonString(), StringComparison.Ordinal);
    }
}
