using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Time spent on tickets, and its totals in reports.</summary>
public sealed class TimeTrackingTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public TimeTrackingTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "time-manager", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private sealed record Setup(ApiClient Ann, ApiClient Lead, ApiClient Requester, WorkItemDto Ticket, Guid Group, string GroupKey);

    /// <summary>A ticket with a team that has an agent and a lead, from someone outside it.</summary>
    private async Task<Setup> SetUpAsync()
    {
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var key = $"time-{Guid.NewGuid():N}"[..13];
        var group = (await ReadAsync<JsonObject>(await root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var requester = new ApiClient(_http!, $"req-{key}");
        var ticket = await ReadAsync<WorkItemDto>(
            await Manager.PostAsync(WorkItems, new { typeKey = "incident", title = key, requesterId = await requester.PersonIdAsync(), assignmentGroupId = group }), HttpStatusCode.Created);
        return new(new(_http!, $"ann-{key}", $"itsm-agents,idp-{key}"), new(_http!, $"lead-{key}", $"itsm-team-leads,idp-{key}"), requester, ticket, group, key);
    }

    private static string TimeOf(WorkItemDto ticket) => $"{WorkItems}/{ticket.Id}/time";

    [Fact]
    public async Task The_team_logs_time_and_requesters_never_see_it()
    {
        _postgres.SkipIfUnavailable();
        var s = await SetUpAsync();
        var time = TimeOf(s.Ticket);
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        await ReadAsync<WorkItemTimeDto>(await s.Ann.PostAsync(time, new { minutes = 90, comment = " Replaced the disk " }));
        var both = await ReadAsync<WorkItemTimeDto>(await s.Lead.PostAsync(time, new { minutes = 15, workedOn = yesterday }));
        Assert.Equal(105, both.TotalMinutes);
        Assert.Equal([(90, "Replaced the disk", false), (15, null, true)], both.Entries!.Select(e => (e.Minutes, e.Comment, e.CanRemove)));
        Assert.Equal(yesterday, both.Entries![1].WorkedOn);

        Assert.Equal(new WorkItemTimeDto(false, null, null), await s.Requester.GetJsonAsync<WorkItemTimeDto>(time));
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Requester.PostAsync(time, new { minutes = 5 })).StatusCode);

        // Another team's agent can't even see the ticket.
        var other = new ApiClient(_http!, "time-other", "itsm-agents");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(time)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(time, new { minutes = 5 })).StatusCode);
    }

    [Fact]
    public async Task People_remove_only_their_own_time()
    {
        _postgres.SkipIfUnavailable();
        var s = await SetUpAsync();
        var time = TimeOf(s.Ticket);
        var entry = Assert.Single((await ReadAsync<WorkItemTimeDto>(await s.Ann.PostAsync(time, new { minutes = 30 }))).Entries!);
        Assert.True(entry.CanRemove);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Lead.DeleteAsync($"{time}/{entry.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Requester.DeleteAsync($"{time}/{entry.Id}")).StatusCode);
        Assert.Equal(0, (await ReadAsync<WorkItemTimeDto>(await s.Ann.DeleteAsync($"{time}/{entry.Id}"))).TotalMinutes);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Ann.DeleteAsync($"{time}/{entry.Id}")).StatusCode);

        foreach (var wrong in new object[] { new { minutes = 0 }, new { minutes = 1441 }, new { minutes = 5, workedOn = "2020-01-01" }, new { minutes = 5, workedOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3) }, new { minutes = 5, comment = new string('x', 501) } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Ann.PostAsync(time, wrong)).StatusCode);
        }
    }

    [Fact]
    public async Task Reports_total_the_time_within_the_callers_reach_by_team()
    {
        _postgres.SkipIfUnavailable();
        var (s, other) = (await SetUpAsync(), await SetUpAsync());
        await ReadAsync<WorkItemTimeDto>(await s.Ann.PostAsync(TimeOf(s.Ticket), new { minutes = 40 }));
        await ReadAsync<WorkItemTimeDto>(await s.Lead.PostAsync(TimeOf(s.Ticket), new { minutes = 20 }));
        await ReadAsync<WorkItemTimeDto>(await s.Ann.PostAsync(TimeOf(s.Ticket), new { minutes = 500, workedOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-60) }));
        await ReadAsync<WorkItemTimeDto>(await other.Ann.PostAsync(TimeOf(other.Ticket), new { minutes = 70 }));

        var mine = (await s.Lead.GetJsonAsync<WorkItemReport>("/api/v1/reports/work-items?days=7")).Time;
        Assert.Equal(60, mine.TotalMinutes);
        Assert.Equal((s.GroupKey, 60L), Assert.Single(mine.ByTeam) is var team ? (team.Group!.Key, team.Minutes) : default);
        Assert.Equal(new ReportTypeTime("incident", 60), Assert.Single(mine.ByCoreType));

        var all = (await Manager.GetJsonAsync<WorkItemReport>("/api/v1/reports/work-items?days=7&coreType=incident")).Time;
        Assert.Contains(all.ByTeam, t => t.Group?.Key == other.GroupKey && t.Minutes == 70);
        Assert.True(all.TotalMinutes >= 130);
    }
}
