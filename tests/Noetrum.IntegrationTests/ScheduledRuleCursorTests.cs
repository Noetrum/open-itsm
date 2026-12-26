using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Access;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Scheduled rules page through their matches across turns, so items a rule already handled (and that it didn't
/// change, so they stay first in line) can't keep later matches waiting.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class ScheduledRuleCursorTests : IClassFixture<PostgresFixture>, IDisposable
{
    private static readonly string[] OnSchedule = ["schedule"];
    private static readonly string[] ToRequester = ["Requester"];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ScheduledRuleCursorTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Automation:MaxScheduledCandidates", "2")
            .WithSetting("Automation:MaxScheduledItemsPerRun", "1");
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient AutomationAdmin => new(_http!, "automation-admin");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private async Task DrainAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 50 && await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
        }
    }

    /// <summary>Makes this rule due, runs the scheduler and its queued work, and returns the items the rule has acted on.</summary>
    private async Task<HashSet<Guid>> TurnAsync(string ruleKey)
    {
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
            var ruleId = await db.Rules.Where(r => r.Key == ruleKey).Select(r => r.Id).SingleAsync(Ct);
            await db.ScheduleStates.Where(s => s.RuleId == ruleId).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastRunAt, x => x.LastRunAt.AddDays(-8)), Ct);
            await scope.ServiceProvider.GetRequiredService<ScheduledRuleRunner>().RunDueAsync(Ct);
        }

        await DrainAsync();
        var runs = await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={ruleKey}");
        return [.. runs.Items.Select(r => r.WorkItemId)];
    }

    [Fact]
    public async Task Later_matches_get_their_turn_when_handled_ones_stay_first()
    {
        _postgres.SkipIfUnavailable();
        var me = await AutomationAdmin.GetJsonAsync<MeResponse>("/api/v1/me");
        if (!me.Roles.Contains("automation_admin"))
        {
            var personId = await AutomationAdmin.PersonIdAsync();
            Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "automation_admin", personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) })).StatusCode);
        }

        var type = Unique("cursor");
        Assert.Equal(HttpStatusCode.Created, (await new ApiClient(_http!, "cfg-admin", "itsm-config-admins").PostAsync("/api/v1/types", new { key = type, name = "Cursor", parentKey = "incident" })).StatusCode);
        var key = Unique("remind");

        // Notifying doesn't change the item, so handled items keep their place at the front of the matches.
        var rule = await AutomationAdmin.PostAsync("/api/v1/automation/rules", new
        {
            key,
            name = "Remind requesters",
            typeKey = type,
            triggers = OnSchedule,
            schedule = new { everyMinutes = 15, filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 3 } } },
            actions = new object[] { new { kind = "Notify", recipients = ToRequester, message = "We're still on it." } },
        });
        Assert.True(rule.StatusCode == HttpStatusCode.Created, await rule.Content.ReadAsStringAsync(Ct));

        var alice = new ApiClient(_http!, "alice");
        var ids = new List<Guid>();
        foreach (var title in new[] { "First", "Second", "Third" })
        {
            var created = await alice.PostAsync("/api/v1/work-items", new { typeKey = type, title, priority = 3 });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            ids.Add((await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id);
        }

        await DrainAsync();

        // One item per turn from two candidates: without resuming, the third turn would see only the first two again.
        Assert.Equal([ids[0]], await TurnAsync(key));
        Assert.Equal(ids.Take(2).ToHashSet(), await TurnAsync(key));
        Assert.Equal(ids.ToHashSet(), await TurnAsync(key));

        // Past the end it starts over, and finds nothing new to do.
        Assert.Equal(3, (await TurnAsync(key)).Count);
        Assert.Equal(3, (await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items.Count);

        // Editing the rule starts it over from the beginning.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
            var ruleId = await db.Rules.Where(r => r.Key == key).Select(r => r.Id).SingleAsync(Ct);
            await scope.ServiceProvider.GetRequiredService<ScheduledRuleRunner>().RunDueAsync(Ct);
            await db.ScheduleStates.Where(s => s.RuleId == ruleId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CursorId, ids[0]).SetProperty(x => x.CursorUpdatedAt, DateTimeOffset.UtcNow), Ct);
        }

        var url = $"/api/v1/automation/rules/{key}";
        var current = await AutomationAdmin.GetAsync(url);
        var edited = await AutomationAdmin.SendIfMatchAsync(HttpMethod.Put, url, new
        {
            name = "Remind requesters, renamed",
            typeKey = type,
            triggers = OnSchedule,
            schedule = new { everyMinutes = 15, filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 3 } } },
            actions = new object[] { new { kind = "Notify", recipients = ToRequester, message = "We're still on it." } },
        }, current.Headers.ETag!.ToString());
        Assert.True(edited.StatusCode == HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
            var ruleId = await db.Rules.Where(r => r.Key == key).Select(r => r.Id).SingleAsync(Ct);
            Assert.Null(await db.ScheduleStates.Where(s => s.RuleId == ruleId).Select(s => s.CursorId).SingleAsync(Ct));
        }
    }
}
