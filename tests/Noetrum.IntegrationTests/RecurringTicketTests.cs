using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Tickets created on a schedule.</summary>
public sealed class RecurringTicketTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Recurring = "/api/v1/recurring-tickets";
    private static readonly string[] Monday = ["Monday"];
    private static readonly string[] Tuesday = ["Tuesday"];
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public RecurringTicketTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "recurring-manager", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static object Daily => new { unit = "Day", every = 1, time = "08:00", timeZone = "Europe/London", startsOn = "2020-01-01" };

    private static object Request(string name, object? ticket = null, object? recurrence = null, bool isEnabled = true, int? dueAfterDays = null, bool skipWhileOpen = false) =>
        new { name, ticket = ticket ?? new { typeKey = "incident", title = name, priority = 4 }, recurrence = recurrence ?? Daily, isEnabled, dueAfterDays, skipWhileOpen };

    private async Task<RecurringTicketDto> AddAsync(object request) => await ReadAsync<RecurringTicketDto>(await Manager.PostAsync(Recurring, request), HttpStatusCode.Created);

    private async Task<RecurringTicketDto> GetAsync(Guid id) => await Manager.GetJsonAsync<RecurringTicketDto>($"{Recurring}/{id}");

    /// <summary>Makes it due, as if its time had come, and runs everything that's due.</summary>
    private async Task<RecurringTicketDto> RunAsync(Guid id)
    {
        await using (var scope = _postgres.Host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
            await db.RecurringTicketStates.Where(s => s.RecurringTicketId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRunAt, DateTimeOffset.UtcNow.AddDays(-3)), Ct);
        }

        // Side by side, as on two servers: still only one ticket.
        await Task.WhenAll(RunDueAsync(), RunDueAsync());
        return await GetAsync(id);
    }

    private async Task RunDueAsync()
    {
        await using var scope = _postgres.Host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RecurringTicketRunner>().RunDueAsync(Ct);
    }

    private async Task<int> CountAsync(string title)
    {
        await using var scope = _postgres.Host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>().WorkItems.CountAsync(w => w.Title == title, Ct);
    }

    [Fact]
    public async Task A_ticket_is_created_when_due_once_and_the_next_one_planned()
    {
        _postgres.SkipIfUnavailable();
        var added = await AddAsync(Request("Check the backups", new { typeKey = "service_request", title = "Check the backups", priority = 4, category = (string?)null }, dueAfterDays: 2));
        Assert.True(added.NextRunAt > DateTimeOffset.UtcNow);
        Assert.Equal(await Manager.PersonIdAsync(), added.Requester.Id);
        Assert.Null(added.LastTicket);

        var ran = await RunAsync(added.Id);
        Assert.Equal(added.NextRunAt, ran.NextRunAt);
        Assert.Equal(added.Etag, ran.Etag);
        Assert.Null(ran.LastProblem);
        Assert.Equal(1, await CountAsync("Check the backups"));
        var ticket = await Manager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{ran.LastTicket!.Id}");
        Assert.Equal((4, added.Requester.Id), (ticket.Priority, ticket.Requester.Id));
        Assert.Equal(ticket.CreatedAt.AddDays(2), ticket.Itil.DueAt!.Value, TimeSpan.FromSeconds(30));

        // Two days are missed, which one ticket makes up for; and nothing more is due.
        await RunDueAsync();
        Assert.Equal(1, await CountAsync("Check the backups"));
        var timeline = await Manager.GetJsonAsync<JsonObject>($"/api/v1/work-items/{ticket.Id}/timeline");
        Assert.Contains(RecurringTicketRunner.RuleKey, timeline.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_can_wait_for_the_last_one_to_be_finished()
    {
        _postgres.SkipIfUnavailable();
        var added = await AddAsync(Request("Water the plants", skipWhileOpen: true));
        var first = await RunAsync(added.Id);
        var skipped = await RunAsync(added.Id);
        Assert.Contains("still open", skipped.LastProblem, StringComparison.Ordinal);
        Assert.Equal(first.LastTicket!.Id, skipped.LastTicket!.Id);
        Assert.Equal(1, await CountAsync("Water the plants"));

        var path = $"/api/v1/work-items/{first.LastTicket.Id}";
        var etag = (await Manager.GetAsync(path)).Headers.ETag!.Tag;
        await ReadAsync<WorkItemDto>(await Manager.PatchAsync(path, """{"status":"resolved","resolutionCode":"solved_permanently"}""", etag));
        var second = await RunAsync(added.Id);
        Assert.Null(second.LastProblem);
        Assert.NotEqual(first.LastTicket.Id, second.LastTicket!.Id);
    }

    [Fact]
    public async Task What_goes_wrong_later_is_shown_and_it_goes_on()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var key = $"rec-{Guid.NewGuid():N}"[..12];
        await ReadAsync<JsonObject>(await root.PostAsync("/api/v1/types", new { key = key.Replace('-', '_'), name = key, parentKey = "incident" }), HttpStatusCode.Created);
        var added = await AddAsync(Request(key, new { typeKey = key.Replace('-', '_'), title = key }));

        // A field that's required from now on, which the schedule doesn't fill in.
        await ReadAsync<JsonObject>(
            await root.PostAsync($"/api/v1/types/{key.Replace('-', '_')}/fields", new { key = "room", label = "Room", type = "Text", isRequired = true }), HttpStatusCode.Created);
        var ran = await RunAsync(added.Id);
        Assert.NotNull(ran.LastProblem);
        Assert.Null(ran.LastTicket);
        Assert.Equal(added.NextRunAt, ran.NextRunAt);
        Assert.Equal(0, await CountAsync(key));
    }

    [Fact]
    public async Task Only_tickets_people_could_create_themselves_can_be_scheduled()
    {
        _postgres.SkipIfUnavailable();
        var agent = new ApiClient(_http!, "recurring-agent", "itsm-agents");
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(Recurring)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsync(Recurring, Request("No"))).StatusCode);

        // A role with only this permission creates tickets for its holder, not for others or into other teams' queues.
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var role = $"planner_{Guid.NewGuid():N}"[..16];
        await ReadAsync<JsonObject>(
            await root.PostAsync("/api/v1/roles", new { key = role, name = role, grants = new[] { new { permission = "workitems.schedule" } } }), HttpStatusCode.Created);
        var planner = new ApiClient(_http!, role);
        await ReadAsync<JsonObject>(await root.PostAsync("/api/v1/role-assignments", new { roleKey = role, personId = await planner.PersonIdAsync() }), HttpStatusCode.Created);
        var group = (await ReadAsync<JsonObject>(await root.PostAsync("/api/v1/groups", new { key = role, name = role }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var requesterId = await Manager.PersonIdAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await planner.PostAsync(Recurring, Request(role, new { typeKey = "incident", title = "x", requesterId }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await planner.PostAsync(Recurring, Request(role, new { typeKey = "incident", title = "x", assignmentGroupId = group }))).StatusCode);
        await ReadAsync<RecurringTicketDto>(await planner.PostAsync(Recurring, Request(role)), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Mistakes_are_named_and_changes_need_the_current_version()
    {
        _postgres.SkipIfUnavailable();
        async Task<string> ErrorOf(object request) => await (await Manager.PostAsync(Recurring, request)).Content.ReadAsStringAsync(Ct);
        object Every(string unit, object extra) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Daily))!.AsObject() is var r
            ? Merge(r, new JsonObject { ["unit"] = unit }, JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(extra))!.AsObject()) : r;
        Assert.Contains("recurrence.weekdays", await ErrorOf(Request("a", recurrence: Every("Week", new { }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.dayOfMonth", await ErrorOf(Request("a", recurrence: Every("Month", new { }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.dayOfMonth", await ErrorOf(Request("a", recurrence: Every("Month", new { dayOfMonth = 32 }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.weekOfMonth", await ErrorOf(Request("a", recurrence: Every("Month", new { weekOfMonth = 5, weekdays = Monday }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.timeZone", await ErrorOf(Request("a", recurrence: Every("Day", new { timeZone = "Mars/Base" }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.time", await ErrorOf(Request("a", recurrence: Every("Day", new { time = "8am" }))), StringComparison.Ordinal);
        Assert.Contains("recurrence.every", await ErrorOf(Request("a", recurrence: Every("Day", new { every = 0 }))), StringComparison.Ordinal);
        Assert.Contains("title", await ErrorOf(Request("a", new { typeKey = "incident", title = "" })), StringComparison.Ordinal);
        Assert.Contains("dueAfterDays", await ErrorOf(Request("a", new { typeKey = "service_request", title = "x", dueAt = DateTimeOffset.UtcNow })), StringComparison.Ordinal);
        Assert.Contains("due", await ErrorOf(Request("a", dueAfterDays: 3)), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await CountAsync("a"));

        var added = await AddAsync(Request("Patch the servers", recurrence: Every("Month", new { weekOfMonth = 2, weekdays = Tuesday })));
        Assert.Contains("name", await ErrorOf(Request("Patch the servers")), StringComparison.Ordinal);
        var path = $"{Recurring}/{added.Id}";
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PutAsync(path, Request("Patch the servers"))).StatusCode);
        var off = await ReadAsync<RecurringTicketDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, path, Request("Patch the servers", isEnabled: false), added.Etag));
        Assert.Null(off.NextRunAt);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Put, path, Request("Patch the servers"), added.Etag)).StatusCode);
        Assert.Null((await RunAsync(added.Id)).NextRunAt);
        Assert.Equal(0, await CountAsync("Patch the servers"));
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, path, null, off.Etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync(path)).StatusCode);
    }

    private static JsonObject Merge(JsonObject target, params JsonObject[] changes)
    {
        foreach (var (key, value) in changes.SelectMany(c => c))
        {
            target[key] = value?.DeepClone();
        }

        return target;
    }
}
