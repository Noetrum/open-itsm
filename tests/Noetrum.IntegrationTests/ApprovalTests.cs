using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Access;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Change approval end to end: the seeded ITIL policies, stage by stage approval, separation of duties, the gate
/// on starting work, and what approvers without other access can see.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class ApprovalTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ApprovalTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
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

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient PolicyAdmin => new(_http!, "approval-admin");

    /// <summary>Approval Policy Admin is privileged, so it's assigned (with an expiry) rather than mapped from a group.</summary>
    private async Task GrantPolicyAdminAsync()
    {
        var me = await PolicyAdmin.GetJsonAsync<MeResponse>("/api/v1/me");
        if (me.Roles.Contains("approval_admin"))
        {
            return;
        }

        var personId = await PolicyAdmin.PersonIdAsync();
        var response = await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "approval_admin", personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private ApiClient User(string subject, string groups) => new(_http!, subject, groups, claims: $"name={subject}");

    /// <summary>A group linked to an IdP group, so people join it by signing in with that group claim.</summary>
    private async Task<(Guid Id, string ExternalId)> GroupAsync(string key)
    {
        var created = await Root.PostAsync("/api/v1/groups", new { key, name = key.ToUpperInvariant(), externalId = $"idp-{key}" });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return ((await created.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>(), $"idp-{key}");
    }

    /// <param name="ApproverClaims">Sign-in groups that put someone in the team and its approvers group.</param>
    private sealed record Cast(Guid TeamId, string TeamKey, string ApproverClaims, ApiClient Lead, Guid LeadId, ApiClient Cab, Guid CabId);

    /// <summary>
    /// A team and its approvers group (<c>{team}-approvers</c>, which the seeded team stage uses) with one lead in both,
    /// and the CAB group (key <c>cab</c>, created once per database) with one member.
    /// </summary>
    private async Task<Cast> CastAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var teamKey = $"team-{suffix}";
        var team = await GroupAsync(teamKey);
        var approvers = await GroupAsync($"{teamKey}-approvers");
        var cabGroup = (await Root.GetJsonAsync<JsonArray>("/api/v1/groups")).Any(g => g!["key"]!.GetValue<string>() == "cab")
            ? (Guid.Empty, "idp-cab")
            : await GroupAsync("cab");
        var approverClaims = $"{team.ExternalId},{approvers.ExternalId}";
        var lead = User($"lead-{suffix}", $"itsm-team-leads,{approverClaims}");
        var cab = User($"cab-{suffix}", $"itsm-change-approvers,{cabGroup.Item2}");
        return new Cast(team.Id, teamKey, approverClaims, lead, await lead.PersonIdAsync(), cab, await cab.PersonIdAsync());
    }

    private async Task<(WorkItemDto Item, string ETag)> ChangeAsync(object body)
    {
        var response = await DeskManager.PostAsync(WorkItems, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return ((await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.Tag);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task DispatchAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 20 && await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
        }
    }

    private static async Task<List<NotificationDto>> NotificationsAsync(ApiClient person) =>
        (await person.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items.ToList();

    private async Task AddChangeTypeAsync(string key, string label)
    {
        var read = await ConfigAdmin.GetAsync("/api/v1/lists/change_type");
        var list = (await read.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
        var items = new JsonArray([.. list["values"]!.AsArray().Select(v => (JsonNode?)new JsonObject { ["key"] = v!["key"]!.DeepClone(), ["label"] = v["label"]!.DeepClone() })]);
        items.Add(new JsonObject { ["key"] = key, ["label"] = label });
        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, "/api/v1/lists/change_type", new JsonObject { ["name"] = list["name"]!.DeepClone(), ["items"] = items }, read.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    private Task<HttpResponseMessage> StartWorkAsync(WorkItemDto item, string etag) =>
        DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"status":"in_progress"}""", etag);

    private async Task<int> RemindAsync()
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApprovalReminderRunner>().RunAsync(Ct);
    }

    /// <summary>Makes the approval's current stage look as if it started this long ago.</summary>
    private async Task AgeStageAsync(Guid approvalId, TimeSpan age)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        var at = DateTimeOffset.UtcNow - age;
        await db.Approvals.Where(a => a.Id == approvalId).ExecuteUpdateAsync(a => a.SetProperty(x => x.StageStartedAt, at), Ct);
    }

    [Fact]
    public async Task Approvers_of_a_stage_that_waited_a_day_are_reminded_once_per_day()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();
        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Patch the firewall", changeType = "normal", assignmentGroupId = cast.TeamId, risk = 2 });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        await DispatchAsync();

        bool Reminded(List<NotificationDto> notifications) => notifications.Any(n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalReminder);
        await RemindAsync();
        await DispatchAsync();
        Assert.False(Reminded(await NotificationsAsync(cast.Lead)));

        await AgeStageAsync(approval.Id, TimeSpan.FromHours(25));
        Assert.True(await RemindAsync() >= 1);
        await DispatchAsync();
        Assert.True(Reminded(await NotificationsAsync(cast.Lead)));
        Assert.False(Reminded(await NotificationsAsync(cast.Cab)));

        // Not again until another day has passed; and the next stage starts its own clock.
        await RemindAsync();
        await DispatchAsync();
        Assert.Single(await NotificationsAsync(cast.Lead), n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalReminder);
        Assert.Equal(HttpStatusCode.OK, (await cast.Lead.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" })).StatusCode);
        await RemindAsync();
        await DispatchAsync();
        Assert.False(Reminded(await NotificationsAsync(cast.Cab)));
    }

    [Fact]
    public async Task Stages_left_waiting_past_the_limit_expire_and_work_stays_blocked()
    {
        _postgres.SkipIfUnavailable();
        using var factory = IntegrationFactory.Create(_postgres.ConnectionString!).WithSetting("Approvals:ExpireAfter", "3.00:00:00");
        using var http = factory.CreateClient();
        var desk = new ApiClient(http, "mia", "itsm-desk-managers");
        var cast = await CastAsync();
        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Rotate the certificates", changeType = "normal", assignmentGroupId = cast.TeamId, risk = 2 });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        await DispatchAsync();

        async Task<int> ExpireAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ApprovalReminderRunner>().ExpireAsync(Ct);
        }

        // Expiry is off unless configured.
        await AgeStageAsync(approval.Id, TimeSpan.FromDays(4));
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<ApprovalReminderRunner>().ExpireAsync(Ct));
        }

        // A stage due to expire isn't reminded first.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApprovalReminderRunner>().RunAsync(Ct);
        }

        await DispatchAsync();
        Assert.DoesNotContain(await NotificationsAsync(cast.Lead), n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalReminder);

        Assert.True(await ExpireAsync() >= 1);
        var approvals = await desk.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{change.Id}/approvals");
        var expired = Assert.Single(approvals, a => a.Id == approval.Id);
        Assert.Equal(ApprovalStatus.Expired, expired.Status);
        Assert.Equal("Expired", expired.Stages[0].Status);
        Assert.NotEqual(HttpStatusCode.OK, (await cast.Lead.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" })).StatusCode);

        // Work can't start on an expired approval; the requester is told and asks again.
        var current = await desk.GetAsync($"{WorkItems}/{change.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, (await StartWorkAsync(change, current.Headers.ETag!.Tag)).StatusCode);
        await DispatchAsync();
        var mia = await NotificationsAsync(DeskManager);
        Assert.Contains(mia, n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalCompleted && n.Summary.Contains("expired", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { })).StatusCode);
    }

    [Fact]
    public async Task A_normal_change_is_approved_by_its_team_then_the_cab_before_work_starts()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();
        var (change, etag) = await ChangeAsync(new { typeKey = "change", title = "Replace the core switch", changeType = "normal", assignmentGroupId = cast.TeamId, risk = 2, backoutPlan = "Swap back." });

        var blocked = await StartWorkAsync(change, etag);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        Assert.Contains("needs approval", await blocked.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        Assert.Equal(("normal_change", ApprovalStatus.Pending, 0), (approval.PolicyKey, approval.Status, approval.CurrentStage));
        Assert.Equal([cast.LeadId], approval.Stages[0].Approvers.Select(a => a.Id));
        Assert.Contains(cast.CabId, approval.Stages[1].Approvers.Select(a => a.Id));
        Assert.Equal(["Pending", "Waiting"], approval.Stages.Select(s => s.Status));
        Assert.Equal(HttpStatusCode.Conflict, (await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { })).StatusCode);

        // The team lead is told their approval is needed; the CAB hears only when its turn comes.
        await DispatchAsync();
        Assert.Contains(await NotificationsAsync(cast.Lead), n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalRequested);
        Assert.DoesNotContain(await NotificationsAsync(cast.Cab), n => n.WorkItemId == change.Id);

        // The CAB's turn comes after the team's.
        var decisions = $"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions";
        Assert.Equal(HttpStatusCode.Forbidden, (await cast.Cab.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);

        var waiting = await cast.Lead.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine");
        var mine = Assert.Single(waiting, p => p.Approval.Id == approval.Id);
        Assert.Equal(("Replace the core switch", "Swap back.", 2), (mine.Item.Title, mine.Item.BackoutPlan, mine.Item.Risk));
        Assert.True(mine.Approval.CanDecide);

        var afterTeam = await ReadAsync<ApprovalDto>(await cast.Lead.PostAsync(decisions, new { verdict = "Approved", comment = "Looks fine" }), HttpStatusCode.OK);
        Assert.Equal((ApprovalStatus.Pending, 1), (afterTeam.Status, afterTeam.CurrentStage));
        Assert.Equal(HttpStatusCode.Forbidden, (await cast.Lead.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);
        Assert.DoesNotContain(await cast.Lead.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"), p => p.Approval.Id == approval.Id);

        Assert.Equal(HttpStatusCode.BadRequest, (await cast.Cab.PostAsync(decisions, new { verdict = "Rejected" })).StatusCode);
        await DispatchAsync();
        Assert.Contains(await NotificationsAsync(cast.Cab), n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalRequested);
        var approved = await ReadAsync<ApprovalDto>(await cast.Cab.PostAsync(decisions, new { verdict = "Approved" }), HttpStatusCode.OK);
        await DispatchAsync();
        Assert.Contains(await NotificationsAsync(DeskManager), n => n.WorkItemId == change.Id && n.Kind == NotificationKind.ApprovalCompleted && n.Summary.EndsWith("was approved", StringComparison.Ordinal));
        Assert.Equal(ApprovalStatus.Approved, approved.Status);
        Assert.Equal(["Approved", "Approved"], approved.Stages.Select(s => s.Status));
        Assert.Equal("Looks fine", approved.Stages[0].Decisions.Single().Comment);
        Assert.Equal(HttpStatusCode.Conflict, (await cast.Cab.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);

        var current = await DeskManager.GetAsync($"{WorkItems}/{change.Id}");
        var started = await StartWorkAsync(change, current.Headers.ETag!.Tag);
        Assert.True(started.StatusCode == HttpStatusCode.OK, await started.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Approvers_see_only_what_they_approve()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();
        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Patch the firewall", changeType = "normal", assignmentGroupId = cast.TeamId });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        var outsider = User($"other-{Guid.NewGuid():N}"[..14], "itsm-change-approvers");

        // A CAB member holds only workitems.approve: no access to the item itself, only to its approvals.
        Assert.NotEqual(HttpStatusCode.OK, (await cast.Cab.GetAsync($"{WorkItems}/{change.Id}")).StatusCode);
        var listed = await ReadAsync<List<ApprovalDto>>(await cast.Cab.GetAsync($"{WorkItems}/{change.Id}/approvals"), HttpStatusCode.OK);
        Assert.Equal(approval.Id, Assert.Single(listed).Id);
        Assert.False(listed[0].CanDecide);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{WorkItems}/{change.Id}/approvals")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" })).StatusCode);
        Assert.Empty(await outsider.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));

        // Approving doesn't come with the right to request or withdraw approval.
        Assert.Equal(HttpStatusCode.Forbidden, (await cast.Cab.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/cancel", new { })).StatusCode);
    }

    [Fact]
    public async Task A_rejection_ends_the_request_and_the_people_involved_cannot_approve_it()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();

        // The lead raised this change, so they can't approve it, and no one else is in the team.
        var (own, _) = await ChangeAsync(new { typeKey = "change", title = "Lead's own change", changeType = "normal", assignmentGroupId = cast.TeamId, requesterId = cast.LeadId });
        var refused = await DeskManager.PostAsync($"{WorkItems}/{own.Id}/approvals", new { });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("No one can give Team approval", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var (change, etag) = await ChangeAsync(new { typeKey = "change", title = "Move the data centre", changeType = "normal", assignmentGroupId = cast.TeamId });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        var rejected = await ReadAsync<ApprovalDto>(
            await cast.Lead.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions", new { verdict = "Rejected", comment = "No backout plan." }), HttpStatusCode.OK);
        Assert.Equal(ApprovalStatus.Rejected, rejected.Status);
        Assert.Equal(["Rejected", "Waiting"], rejected.Stages.Select(s => s.Status));
        Assert.Equal(HttpStatusCode.BadRequest, (await StartWorkAsync(change, etag)).StatusCode);

        // A new request can follow, and the requester can withdraw it.
        var again = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        var cancelled = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals/{again.Id}/cancel", new { }), HttpStatusCode.OK);
        Assert.Equal(ApprovalStatus.Cancelled, cancelled.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await cast.Lead.PostAsync($"{WorkItems}/{change.Id}/approvals/{again.Id}/decisions", new { verdict = "Approved" })).StatusCode);
        Assert.Equal([ApprovalStatus.Cancelled, ApprovalStatus.Rejected], (await DeskManager.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{change.Id}/approvals")).Select(a => a.Status));

        // Emergency changes go to the ECAB group, which doesn't exist here: refused, nothing guessed.
        var (emergency, _) = await ChangeAsync(new { typeKey = "change", title = "Stop the leak", changeType = "emergency", assignmentGroupId = cast.TeamId });
        var noEcab = await DeskManager.PostAsync($"{WorkItems}/{emergency.Id}/approvals", new { });
        Assert.Equal(HttpStatusCode.BadRequest, noEcab.StatusCode);
        Assert.Contains("'ecab'", await noEcab.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Team_approval_comes_from_the_teams_approvers_group_not_the_whole_team()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();
        await GrantPolicyAdminAsync();
        var seeded = await PolicyAdmin.GetJsonAsync<ApprovalPolicyDto>("/api/v1/approval-policies/normal_change");
        Assert.Equal(("team", ApproverSource.TeamApprovers, "-approvers"), (seeded.Stages[0].Key, seeded.Stages[0].Source, seeded.Stages[0].ApproverGroupSuffix));

        // A team member outside the approvers group is never asked.
        var member = User($"member-{Guid.NewGuid():N}"[..16], $"itsm-team-leads,{(await Root.GetJsonAsync<JsonObject>($"/api/v1/groups/{cast.TeamId}"))["externalId"]!.GetValue<string>()}");
        var memberId = await member.PersonIdAsync();
        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Patch the router", changeType = "normal", assignmentGroupId = cast.TeamId });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { }), HttpStatusCode.Created);
        Assert.Equal([cast.LeadId], approval.Stages[0].Approvers.Select(a => a.Id));
        Assert.DoesNotContain(memberId, approval.Stages[0].Approvers.Select(a => a.Id));
        Assert.NotEqual(HttpStatusCode.OK, (await member.PostAsync($"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" })).StatusCode);

        // A team without an approvers group can't be asked: approval fails closed and says which group to create.
        var lone = await GroupAsync($"lone-{Guid.NewGuid():N}"[..13]);
        var (orphan, _) = await ChangeAsync(new { typeKey = "change", title = "Lone change", changeType = "normal", assignmentGroupId = lone.Id });
        var refused = await DeskManager.PostAsync($"{WorkItems}/{orphan.Id}/approvals", new { });
        Assert.NotEqual(HttpStatusCode.Created, refused.StatusCode);
        Assert.Contains("-approvers", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Suffixes are required, start with a separator (team "net" never maps to group "nets"), and are validated.
        foreach (var suffix in new[] { null, "s", "Bad Suffix!" })
        {
            var stages = new object[] { new { key = "team", name = "Team", source = "TeamApprovers", approverGroupSuffix = suffix } };
            Assert.Equal(HttpStatusCode.BadRequest, (await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "bad_suffix", name = "Bad", changeType = "minor", stages })).StatusCode);
        }
    }

    [Fact]
    public async Task One_person_decides_one_stage_and_whoever_works_the_change_cannot_approve_it()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();

        // Someone in both the team and the CAB approves the team stage, then has to leave the CAB stage to others.
        var both = User($"both-{Guid.NewGuid():N}"[..14], $"itsm-team-leads,idp-cab,{cast.ApproverClaims}");
        var bothId = await both.PersonIdAsync();
        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Rotate certificates", changeType = "normal", assignmentGroupId = cast.TeamId });
        var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{change.Id}/approvals", new { comment = "Expiring Friday" }), HttpStatusCode.Created);
        Assert.Equal("Expiring Friday", approval.RequestComment);
        Assert.Contains(bothId, approval.Stages[1].Approvers.Select(a => a.Id));
        var decisions = $"{WorkItems}/{change.Id}/approvals/{approval.Id}/decisions";
        await ReadAsync<ApprovalDto>(await both.PostAsync(decisions, new { verdict = "Approved" }), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Forbidden, (await both.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);
        Assert.DoesNotContain(await both.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"), p => p.Approval.Id == approval.Id);

        // The assignee implements the change, so they aren't asked to approve it.
        var (assigned, _) = await ChangeAsync(new { typeKey = "change", title = "Assigned change", changeType = "normal", assignmentGroupId = cast.TeamId, assigneeId = cast.LeadId });
        var withoutAssignee = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{assigned.Id}/approvals", new { }), HttpStatusCode.Created);
        Assert.DoesNotContain(cast.LeadId, withoutAssignee.Stages[0].Approvers.Select(a => a.Id));
        Assert.Contains(bothId, withoutAssignee.Stages[0].Approvers.Select(a => a.Id));

        // Someone who becomes the assignee after the request can't decide it either.
        var (later, laterEtag) = await ChangeAsync(new { typeKey = "change", title = "Later assignee", changeType = "normal", assignmentGroupId = cast.TeamId });
        var laterApproval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{later.Id}/approvals", new { }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{later.Id}", $$"""{"assigneeId":"{{cast.LeadId}}"}""", laterEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cast.Lead.PostAsync($"{WorkItems}/{later.Id}/approvals/{laterApproval.Id}/decisions", new { verdict = "Approved" })).StatusCode);
    }

    [Fact]
    public async Task Editing_what_was_approved_or_the_policy_needs_approval_again()
    {
        _postgres.SkipIfUnavailable();
        var cast = await CastAsync();
        async Task ApproveAsync(Guid itemId)
        {
            var approval = await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{itemId}/approvals", new { }), HttpStatusCode.Created);
            await ReadAsync<ApprovalDto>(await cast.Lead.PostAsync($"{WorkItems}/{itemId}/approvals/{approval.Id}/decisions", new { verdict = "Approved" }), HttpStatusCode.OK);
            var done = await ReadAsync<ApprovalDto>(await cast.Cab.PostAsync($"{WorkItems}/{itemId}/approvals/{approval.Id}/decisions", new { verdict = "Approved" }), HttpStatusCode.OK);
            Assert.Equal(ApprovalStatus.Approved, done.Status);
        }

        async Task<string> ETagAsync(Guid itemId) => (await DeskManager.GetAsync($"{WorkItems}/{itemId}")).Headers.ETag!.Tag;

        var (change, _) = await ChangeAsync(new { typeKey = "change", title = "Upgrade the database", changeType = "normal", assignmentGroupId = cast.TeamId, backoutPlan = "Restore the snapshot." });
        await ApproveAsync(change.Id);

        // A new title voids the approval, as a new backout plan does.
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"title":"Replace the database"}""", await ETagAsync(change.Id))).StatusCode);
        Assert.Equal(ApprovalStatus.Superseded, (await DeskManager.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{change.Id}/approvals"))[0].Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"status":"in_progress"}""", await ETagAsync(change.Id))).StatusCode);
        await ApproveAsync(change.Id);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"backoutPlan":"Hope."}""", await ETagAsync(change.Id))).StatusCode);
        Assert.Equal(ApprovalStatus.Superseded, (await DeskManager.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{change.Id}/approvals"))[0].Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"status":"in_progress"}""", await ETagAsync(change.Id))).StatusCode);

        // Approved again and started: its plan is now fixed until it moves back.
        await ApproveAsync(change.Id);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"status":"in_progress"}""", await ETagAsync(change.Id))).StatusCode);
        var underway = await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"risk":1}""", await ETagAsync(change.Id));
        Assert.Equal(HttpStatusCode.BadRequest, underway.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"{WorkItems}/{change.Id}", """{"title":"Something else"}""", await ETagAsync(change.Id))).StatusCode);
        Assert.Contains("under way as approved", await underway.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // A stricter policy (any edit) means approvals given under the old one no longer count.
        var (second, _) = await ChangeAsync(new { typeKey = "change", title = "Second change", changeType = "normal", assignmentGroupId = cast.TeamId });
        await ApproveAsync(second.Id);
        await GrantPolicyAdminAsync();
        var policy = await PolicyAdmin.GetAsync("/api/v1/approval-policies/normal_change");
        var body = (await policy.Content.ReadFromJsonAsync<ApprovalPolicyDto>(ApiClient.Json, Ct))!;
        var edited = await PolicyAdmin.SendIfMatchAsync(HttpMethod.Put, "/api/v1/approval-policies/normal_change",
            new { name = body.Name, description = body.Description, changeType = body.ChangeType, isActive = true, stages = body.Stages }, policy.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"{WorkItems}/{second.Id}", """{"status":"in_progress"}""", await ETagAsync(second.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{WorkItems}/{second.Id}/approvals", new { })).StatusCode);
    }

    [Fact]
    public async Task Standard_changes_start_without_approval_but_unclassified_ones_do_not()
    {
        _postgres.SkipIfUnavailable();
        var (standard, standardEtag) = await ChangeAsync(new { typeKey = "change", title = "Add a printer", changeType = "standard" });
        var (unclassified, unclassifiedEtag) = await ChangeAsync(new { typeKey = "change", title = "Something" });

        Assert.Equal(HttpStatusCode.OK, (await StartWorkAsync(standard, standardEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await DeskManager.PostAsync($"{WorkItems}/{standard.Id}/approvals", new { })).StatusCode);
        var refused = await StartWorkAsync(unclassified, unclassifiedEtag);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Set the change type", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Reclassifying a change that already started needs approval too.
        var current = await DeskManager.GetAsync($"{WorkItems}/{standard.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PatchAsync($"{WorkItems}/{standard.Id}", """{"changeType":"normal"}""", current.Headers.ETag!.Tag)).StatusCode);

        // Incidents aren't affected.
        var incident = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Printer jam" });
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{(await incident.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id}", """{"status":"in_progress"}""", incident.Headers.ETag!.Tag)).StatusCode);
    }

    [Fact]
    public async Task Administrators_manage_approval_policies()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigAdmin.GetAsync("/api/v1/approval-policies")).StatusCode);
        await GrantPolicyAdminAsync();
        var seeded = await PolicyAdmin.GetJsonAsync<List<ApprovalPolicyDto>>("/api/v1/approval-policies");
        Assert.Equal(["emergency_change", "normal_change"], seeded.Select(p => p.Key).Where(k => k.EndsWith("_change", StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.Forbidden, (await DeskManager.GetAsync("/api/v1/approval-policies")).StatusCode);

        var stages = new[] { new { key = "owner", name = "Service owner", source = "Person", personId = await DeskManager.PersonIdAsync() } };
        Assert.Equal(HttpStatusCode.Conflict, (await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "second_normal", name = "Second", changeType = "normal", stages })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "bad", name = "Bad", changeType = "minor", stages = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "bad", name = "Bad", changeType = "minor", stages = new[] { new { key = "g", name = "G", source = "Group" } } })).StatusCode);

        // The change type must be a value of the change_type list.
        Assert.Equal(HttpStatusCode.BadRequest, (await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "minor_change", name = "Minor change", changeType = "minor", stages })).StatusCode);
        await AddChangeTypeAsync("minor", "Minor");

        var created = await PolicyAdmin.PostAsync("/api/v1/approval-policies", new { key = "minor_change", name = "Minor change", changeType = "minor", stages });
        var policy = await ReadAsync<ApprovalPolicyDto>(created, HttpStatusCode.Created);
        Assert.Equal((ApproverSource.Person, (string?)null), (policy.Stages[0].Source, policy.Stages[0].GroupKey));

        var update = new { name = "Minor change", changeType = "minor", isActive = false, stages };
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await PolicyAdmin.PutAsync("/api/v1/approval-policies/minor_change", update)).StatusCode);
        var updated = await PolicyAdmin.SendIfMatchAsync(HttpMethod.Put, "/api/v1/approval-policies/minor_change", update, created.Headers.ETag!.Tag);
        Assert.False((await ReadAsync<ApprovalPolicyDto>(updated, HttpStatusCode.OK)).IsActive);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await PolicyAdmin.SendIfMatchAsync(HttpMethod.Delete, "/api/v1/approval-policies/minor_change", null, created.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PolicyAdmin.SendIfMatchAsync(HttpMethod.Delete, "/api/v1/approval-policies/minor_change", null, updated.Headers.ETag!.Tag)).StatusCode);
    }
}
