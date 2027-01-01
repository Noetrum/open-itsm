using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Live chats on a ticket: who can start and answer one, what stays on the ticket, and how they end.</summary>
public sealed class LiveChatTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private const string Availability = "/api/v1/me/chat-availability";
    private static readonly string[] Hello = ["Hello?"];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _host;
    private readonly HttpClient? _http;

    public LiveChatTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _host = postgres.ConnectionString is null
            ? null
            : postgres.HostWith(f => f.WithServices(s => s.AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.UtcNow))));
        _http = _host?.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Manager => new(_http!, "chat-manager", "itsm-desk-managers");

    private FakeTimeProvider Clock => (FakeTimeProvider)_host!.Services.GetRequiredService<TimeProvider>();

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task ExpectAsync(HttpStatusCode expected, Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }

    /// <summary>A ticket of a team with chat on, its requester, and two of the team's agents. Nobody is available yet.</summary>
    private sealed record Desk(Guid Group, string Key, string Chat, Guid Ticket, ApiClient Rita, ApiClient Ann, Guid AnnId, ApiClient Bo);

    private async Task<Desk> DeskAsync()
    {
        foreach (var (setting, value) in new[] { ("chat.enabled", 1), ("chat.max_per_agent", 3) })
        {
            await SetAsync(setting, value);
        }

        var key = $"chat-{Guid.NewGuid():N}"[..13];
        var group = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" })))["id"]!.GetValue<Guid>();
        var (rita, ann, bo) = (new ApiClient(_http!, $"rita-{key}"), Member("ann", key), Member("bo", key));
        var annId = await ann.PersonIdAsync();
        await bo.PersonIdAsync();
        await ExpectAsync(HttpStatusCode.NoContent, Manager.PutAsync($"/api/v1/chat-teams/{group}"));
        var ticket = await TicketAsync(rita, group);
        return new Desk(group, key, $"{WorkItems}/{ticket}/chat", ticket, rita, ann, annId, bo);
    }

    private ApiClient Member(string name, string key) => new(_http!, $"{name}-{key}", $"itsm-agents,idp-{key}");

    private async Task SetAsync(string setting, int value)
    {
        var current = (await Root.GetJsonAsync<JsonArray>("/api/v1/settings")).Single(s => s!["key"]!.GetValue<string>() == setting)!;
        if (current["value"]!.GetValue<int>() != value)
        {
            await ExpectAsync(HttpStatusCode.OK, Root.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/settings/{setting}", new { value }, current["etag"]!.GetValue<string>()));
        }
    }

    private async Task<Guid> TicketAsync(ApiClient requester, Guid group)
    {
        var id = (await ReadAsync<WorkItemDto>(await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "No sound" }))).Id;
        var current = await Manager.GetAsync($"{WorkItems}/{id}");
        await ExpectAsync(HttpStatusCode.OK, Manager.PatchAsync($"{WorkItems}/{id}", $$"""{"assignmentGroupId":"{{group}}"}""", current.Headers.ETag!.Tag));
        return id;
    }

    private static Task<HttpResponseMessage> SayAsync(ApiClient who, string chat, string body) => who.PostAsync($"{chat}/messages", new { body });

    private static async Task<WorkItemChatDto> StartAsync(Desk desk)
    {
        await ExpectAsync(HttpStatusCode.NoContent, desk.Ann.PutAsync(Availability));
        return await ReadAsync<WorkItemChatDto>(await desk.Rita.PostAsync(desk.Chat, new { body = "Hello?" }));
    }

    private async Task SweepAsync()
    {
        await using var scope = _host!.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ChatSweeper>().RunAsync(Ct);
    }

    private async Task<T> QueryAsync<T>(Func<ServiceDeskDbContext, Task<T>> query)
    {
        await using var scope = _host!.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>());
    }

    private async Task<JsonObject> EndedEventAsync(Guid ticket)
    {
        var payloads = await QueryAsync(db => db.OutboxMessages.AsNoTracking().Where(m => m.Type == WorkItemEvents.ChatEnded).Select(m => m.Payload).ToListAsync(Ct));
        return Assert.Single(payloads.Select(p => JsonNode.Parse(p)!.AsObject()), p => p["id"]!.GetValue<Guid>() == ticket);
    }

    [Fact]
    public async Task A_chat_is_answered_once_and_stays_on_the_ticket()
    {
        _postgres.SkipIfUnavailable();
        var desk = await DeskAsync();
        Assert.False((await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).CanStart);
        await ExpectAsync(HttpStatusCode.Conflict, desk.Rita.PostAsync(desk.Chat, new { body = "Hello?" }));

        var started = await StartAsync(desk);
        Assert.Equal((ChatStatus.Waiting, true, false), (started.Chat!.Status, started.Chat.IsRequester, started.CanAnswer));
        Assert.Equal(Hello, started.Messages.Select(m => m.Body));
        await ExpectAsync(HttpStatusCode.Conflict, desk.Rita.PostAsync(desk.Chat, new { body = "Again" }));
        await ExpectAsync(HttpStatusCode.Forbidden, SayAsync(desk.Ann, desk.Chat, "Not mine yet"));
        Assert.Equal(desk.Ticket, Assert.Single((await desk.Bo.GetJsonAsync<MyChatsDto>("/api/v1/me/chats")).Items, c => c.WorkItemId == desk.Ticket).WorkItemId);

        var accepts = await Task.WhenAll(desk.Ann.PostAsync($"{desk.Chat}/accept", new { }), desk.Bo.PostAsync($"{desk.Chat}/accept", new { }));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], accepts.Select(a => a.StatusCode).Order());
        var (agent, other) = accepts[0].IsSuccessStatusCode ? (desk.Ann, desk.Bo) : (desk.Bo, desk.Ann);
        var ticket = await Manager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{desk.Ticket}");
        Assert.Equal(await agent.PersonIdAsync(), ticket.Assignee?.Id);
        await ExpectAsync(HttpStatusCode.Forbidden, SayAsync(other, desk.Chat, "Me too"));

        // Messages sent at the same moment each get a place of their own.
        foreach (var sent in await Task.WhenAll(Enumerable.Range(0, 8).Select(i => SayAsync(i % 2 == 0 ? agent : desk.Rita, desk.Chat, $"Line {i}"))))
        {
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        var all = (await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).Messages;
        Assert.Equal(Enumerable.Range(1, 9), all.Select(m => m.Sequence));
        Assert.Equal(all.Skip(6).Select(m => m.Body), (await desk.Rita.GetJsonAsync<WorkItemChatDto>($"{desk.Chat}?after=6")).Messages.Select(m => m.Body));

        await ExpectAsync(HttpStatusCode.NoContent, agent.PostAsync($"{desk.Chat}/end", new { }));
        await ExpectAsync(HttpStatusCode.NoContent, desk.Rita.PostAsync($"{desk.Chat}/end", new { }));
        await ExpectAsync(HttpStatusCode.Conflict, SayAsync(desk.Rita, desk.Chat, "Too late"));
        var notes = (await desk.Rita.GetJsonAsync<NotePage>($"{WorkItems}/{desk.Ticket}/notes")).Items;
        Assert.Equal(9, notes.Count(n => n.ChatId == started.Chat.Id && n.Visibility == NoteVisibility.Public));
    }

    [Fact]
    public async Task Only_people_who_may_answer_this_ticket_count_as_available_or_see_its_chat()
    {
        _postgres.SkipIfUnavailable();
        var desk = await DeskAsync();
        var stranger = Member("stranger", "other-team");
        await ExpectAsync(HttpStatusCode.NoContent, stranger.PutAsync(Availability));
        Assert.False((await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).CanStart);

        await StartAsync(desk);

        await ExpectAsync(HttpStatusCode.NotFound, stranger.GetAsync(desk.Chat));
        await ExpectAsync(HttpStatusCode.NotFound, stranger.PostAsync($"{desk.Chat}/accept", new { }));
        Assert.DoesNotContain((await stranger.GetJsonAsync<MyChatsDto>("/api/v1/me/chats")).Items, c => c.WorkItemId == desk.Ticket);
        await ExpectAsync(HttpStatusCode.Forbidden, desk.Rita.PostAsync($"{desk.Chat}/accept", new { }));
        await ExpectAsync(HttpStatusCode.Forbidden, desk.Rita.PutAsync(Availability));
        await ExpectAsync(HttpStatusCode.Forbidden, desk.Ann.PutAsync($"/api/v1/chat-teams/{desk.Group}"));
        await ExpectAsync(HttpStatusCode.Forbidden, Manager.PostAsync(desk.Chat, new { body = "For Rita" }));

        // Another ticket of hers has to wait until this chat is over.
        await ExpectAsync(HttpStatusCode.Conflict, desk.Rita.PostAsync($"{WorkItems}/{await TicketAsync(desk.Rita, desk.Group)}/chat", new { body = "Second" }));
    }

    [Fact]
    public async Task Someone_answers_no_more_chats_than_allowed()
    {
        _postgres.SkipIfUnavailable();
        var (first, second) = (await DeskAsync(), await DeskAsync());
        await StartAsync(first);
        await StartAsync(second);
        await SetAsync("chat.max_per_agent", 1);

        // Both at once: the limit holds.
        var accepts = await Task.WhenAll(Manager.PostAsync($"{first.Chat}/accept", new { }), Manager.PostAsync($"{second.Chat}/accept", new { }));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], accepts.Select(a => a.StatusCode).Order());
        foreach (var desk in new[] { first, second })
        {
            await ExpectAsync(HttpStatusCode.NoContent, desk.Rita.PostAsync($"{desk.Chat}/end", new { }));
        }
    }

    [Fact]
    public async Task A_chat_nobody_answers_ends_and_the_team_hears_of_it()
    {
        _postgres.SkipIfUnavailable();
        var desk = await DeskAsync();
        await StartAsync(desk);
        for (var minute = 0; minute < 5; minute++)
        {
            await SweepAsync();
            Assert.Equal(ChatStatus.Waiting, (await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).Chat!.Status);
            Clock.Advance(TimeSpan.FromMinutes(1));
            await ExpectAsync(HttpStatusCode.NoContent, desk.Rita.PutAsync($"{desk.Chat}/seen", new { sequence = 1 }));
        }

        await SweepAsync();

        Assert.Equal(ChatEndReason.Unanswered, (await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).Chat!.EndReason);
        var ended = await EndedEventAsync(desk.Ticket);
        Assert.Equal((false, true), (ended["unseenByRequester"]!.GetValue<bool>(), ended["unseenByTeam"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task When_the_agent_leaves_someone_else_can_answer_and_when_the_requester_leaves_it_ends()
    {
        _postgres.SkipIfUnavailable();
        var desk = await DeskAsync();
        await StartAsync(desk);
        await ExpectAsync(HttpStatusCode.OK, desk.Ann.PostAsync($"{desk.Chat}/accept", new { }));
        var audited = await QueryAsync(db => db.AuditEntries.CountAsync(e => e.EntityType == "servicedesk.chat", Ct));
        Clock.Advance(Chat.LeftAfter);
        await ExpectAsync(HttpStatusCode.NoContent, desk.Rita.PutAsync($"{desk.Chat}/seen", new { sequence = 1 }));
        await ExpectAsync(HttpStatusCode.BadRequest, desk.Rita.PutAsync($"{desk.Chat}/seen", new { sequence = 2 }));
        Assert.Equal(audited, await QueryAsync(db => db.AuditEntries.CountAsync(e => e.EntityType == "servicedesk.chat", Ct)));
        await SweepAsync();
        Assert.Equal((ChatStatus.Waiting, null), (await desk.Rita.GetJsonAsync<WorkItemChatDto>(desk.Chat)).Chat is { } waiting ? (waiting.Status, waiting.AgentName) : default);

        await ExpectAsync(HttpStatusCode.OK, desk.Bo.PostAsync($"{desk.Chat}/accept", new { }));
        Assert.Equal(desk.AnnId, (await Manager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{desk.Ticket}")).Assignee?.Id);
        await ExpectAsync(HttpStatusCode.OK, SayAsync(desk.Bo, desk.Chat, "Still there?"));
        Clock.Advance(Chat.LeftAfter);
        await ExpectAsync(HttpStatusCode.NoContent, desk.Bo.PutAsync($"{desk.Chat}/seen", new { sequence = 2 }));
        await SweepAsync();

        Assert.Equal(ChatEndReason.RequesterLeft, (await desk.Bo.GetJsonAsync<WorkItemChatDto>(desk.Chat)).Chat!.EndReason);
        var ended = await EndedEventAsync(desk.Ticket);
        Assert.Equal((true, false), (ended["unseenByRequester"]!.GetValue<bool>(), ended["unseenByTeam"]!.GetValue<bool>()));
    }
}
