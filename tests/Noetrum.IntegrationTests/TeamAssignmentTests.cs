using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Tickets routed to a team finding an assignee by themselves, in turn or by open work.</summary>
public sealed class TeamAssignmentTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Teams = "/api/v1/automatic-assignment";
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public TeamAssignmentTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Manager => new(_http!, "team-manager", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private sealed record Team(Guid Id, ApiClient Ann, Guid AnnId, ApiClient Bo, Guid BoId);

    /// <summary>A team with two agents, and a member who may not work on tickets.</summary>
    private async Task<Team> TeamAsync(AssignmentMode mode)
    {
        var key = $"team-{Guid.NewGuid():N}"[..13];
        var id = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        ApiClient Member(string name, string? role) => new(_http!, $"{name}-{key}", role is null ? $"idp-{key}" : $"{role},idp-{key}");
        var (ann, bo) = (Member("ann", "itsm-agents"), Member("bo", "itsm-agents"));
        await Member("cy", null).PersonIdAsync();
        Assert.Equal(mode, (await ReadAsync<TeamAssignmentDto>(await Manager.PutAsync($"{Teams}/{id}", new { mode = mode.ToString() }))).Mode);
        return new Team(id, ann, await ann.PersonIdAsync(), bo, await bo.PersonIdAsync());
    }

    private async Task<WorkItemDto> RaiseAsync(Guid? group) =>
        await ReadAsync<WorkItemDto>(await Manager.PostAsync(WorkItems, new { typeKey = "incident", title = "Paper jam", assignmentGroupId = group }), HttpStatusCode.Created);

    private async Task<WorkItemDto> PatchAsync(Guid id, object change)
    {
        var current = await Manager.GetAsync($"{WorkItems}/{id}");
        return await ReadAsync<WorkItemDto>(await Manager.PatchAsync($"{WorkItems}/{id}", JsonSerializer.Serialize(change), current.Headers.ETag!.Tag));
    }

    [Fact]
    public async Task Members_get_new_tickets_in_turn_when_created_and_when_routed()
    {
        _postgres.SkipIfUnavailable();
        var team = await TeamAsync(AssignmentMode.InTurn);
        var first = (await RaiseAsync(team.Id)).Assignee!.Id;

        var routed = await PatchAsync((await RaiseAsync(null)).Id, new { assignmentGroupId = team.Id });
        var second = routed.Assignee!.Id;
        Assert.Equal(new[] { team.AnnId, team.BoId }.Order(), new[] { first, second }.Order());
        Assert.Equal(first, (await RaiseAsync(team.Id)).Assignee!.Id);

        // The timeline says it wasn't the person who routed it.
        var changes = (await Manager.GetJsonAsync<TimelinePage>($"{WorkItems}/{routed.Id}/timeline?show=Changes")).Items.SelectMany(e => e.Changes).ToList();
        Assert.Equal(TeamAssigner.RuleKey, Assert.Single(changes, c => c.Field == "assigneeId").RuleKey);
        Assert.Null(Assert.Single(changes, c => c.Field == "assignmentGroupId").RuleKey);

        // Someone who puts a ticket back leaves it for the others to take.
        Assert.Null((await PatchAsync(routed.Id, new { assigneeId = (Guid?)null })).Assignee);
    }

    [Fact]
    public async Task The_least_busy_member_gets_it_unless_they_paused_or_asked_for_it_themselves()
    {
        _postgres.SkipIfUnavailable();
        var team = await TeamAsync(AssignmentMode.LeastOpen);
        var busy = await ReadAsync<WorkItemDto>(
            await Manager.PostAsync(WorkItems, new { typeKey = "incident", title = "Big one", assignmentGroupId = team.Id, assigneeId = team.AnnId }), HttpStatusCode.Created);
        Assert.Equal(team.AnnId, busy.Assignee!.Id);
        var quick = await RaiseAsync(team.Id);
        Assert.Equal(team.BoId, quick.Assignee!.Id);
        await PatchAsync(quick.Id, new { status = "resolved", resolutionCode = "solved_permanently" });
        Assert.Equal(team.BoId, (await RaiseAsync(team.Id)).Assignee!.Id);

        var until = DateTimeOffset.UtcNow.AddDays(1);
        Assert.True((await ReadAsync<AssignmentPauseDto>(await team.Bo.PutAsync("/api/v1/me/assignment-pause", new { until }))).IsPaused);
        Assert.Equal(team.AnnId, (await RaiseAsync(team.Id)).Assignee!.Id);
        var members = await Manager.GetJsonAsync<List<TeamMemberDto>>($"{Teams}/{team.Id}/members");
        Assert.Equal(3, members.Count);
        Assert.Equal((true, true, 1), Assert.Single(members, m => m.PersonId == team.BoId) is var bo ? (bo.CanWork, bo.Pause.IsPaused, bo.OpenItems) : default);
        Assert.Single(members, m => !m.CanWork);

        // Ann's own request isn't for Ann, and Bo is away, so it waits in the queue.
        var own = await ReadAsync<WorkItemDto>(
            await Manager.PostAsync(WorkItems, new { typeKey = "incident", title = "My mouse", assignmentGroupId = team.Id, requesterId = team.AnnId }), HttpStatusCode.Created);
        Assert.Null(own.Assignee);

        Assert.False((await ReadAsync<AssignmentPauseDto>(await Manager.DeleteAsync($"{Teams}/pauses/{team.BoId}"))).IsPaused);
        Assert.False((await team.Bo.GetJsonAsync<AssignmentPauseDto>("/api/v1/me/assignment-pause")).IsPaused);
        Assert.Equal(team.BoId, (await RaiseAsync(team.Id)).Assignee!.Id);
    }

    [Fact]
    public async Task Teams_choose_it_themselves_and_only_queue_managers_may()
    {
        _postgres.SkipIfUnavailable();
        var team = await TeamAsync(AssignmentMode.InTurn);
        Assert.Contains(await Manager.GetJsonAsync<List<TeamAssignmentDto>>(Teams), t => t.Group.Id == team.Id);
        await ReadAsync<TeamAssignmentDto>(await Manager.PutAsync($"{Teams}/{team.Id}", new { mode = "Off" }));
        Assert.DoesNotContain(await Manager.GetJsonAsync<List<TeamAssignmentDto>>(Teams), t => t.Group.Id == team.Id);
        Assert.Null((await RaiseAsync(team.Id)).Assignee);

        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ann.PutAsync($"{Teams}/{team.Id}", new { mode = "InTurn" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ann.PutAsync($"{Teams}/pauses/{team.BoId}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PutAsync($"{Teams}/{Guid.NewGuid()}", new { mode = "InTurn" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.PutAsync($"{Teams}/pauses/{Guid.NewGuid()}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await team.Ann.PutAsync("/api/v1/me/assignment-pause", new { until = DateTimeOffset.UtcNow.AddHours(-1) })).StatusCode);
    }

    [Fact]
    public async Task Undoing_a_bulk_move_puts_back_who_had_it_without_giving_it_to_someone_new()
    {
        _postgres.SkipIfUnavailable();
        var (from, to) = (await TeamAsync(AssignmentMode.InTurn), await TeamAsync(AssignmentMode.InTurn));
        var waiting = await PatchAsync((await RaiseAsync(from.Id)).Id, new { assigneeId = (Guid?)null });
        var taken = await RaiseAsync(from.Id);

        var run = await ReadAsync<WorkItemCommandRunResult>(await Manager.PostAsync(
            $"{WorkItems}/bulk-update", new { typeKey = "incident", workItemIds = new[] { waiting.Id, taken.Id }, patch = new { assignmentGroupId = to.Id, assigneeId = (Guid?)null } }));
        Assert.NotNull((await Manager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{waiting.Id}")).Assignee);

        Assert.Equal(2, (await ReadAsync<WorkItemCommandRunResult>(await Manager.PostAsync($"{WorkItems}/bulk-runs/{run.RunId}/undo", new { }))).Applied);
        var back = await Manager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{waiting.Id}");
        Assert.Equal((from.Id, null), (back.AssignmentGroup!.Id, back.Assignee?.Id));
        back = await Manager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{taken.Id}");
        Assert.Equal((from.Id, taken.Assignee!.Id), (back.AssignmentGroup!.Id, back.Assignee?.Id));
    }
}
