using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Access;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;
using Npgsql;

namespace Noetrum.IntegrationTests;

/// <summary>Scheduled automation rules against real Postgres: due rules find items in SQL and act on each once per change.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class ScheduledRulesTests : IClassFixture<PostgresFixture>, IDisposable
{
    private static readonly string[] OnSchedule = ["schedule"];
    private static readonly string[] OnCreated = ["workitem.created"];
    private static readonly string[] OnUpdated = ["workitem.updated"];
    private static readonly string[] Mixed = ["schedule", "workitem.created"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ScheduledRulesTests(PostgresFixture postgres)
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

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient AutomationAdmin => new(_http!, "automation-admin");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Alice => new(_http!, "alice");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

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

    private async Task<int> RunSchedulerAsync()
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ScheduledRuleRunner>().RunDueAsync(Ct);
    }

    /// <summary>Makes every scheduled rule due again, as if its interval had passed.</summary>
    private async Task RewindSchedulesAsync()
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
        await db.ScheduleStates.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastRunAt, x => x.LastRunAt.AddDays(-8)), Ct);
    }

    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("sched");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Scheduled", parentKey = "incident" })).StatusCode);
        return type;
    }

    private async Task GrantAutomationAdminAsync()
    {
        var me = await AutomationAdmin.GetJsonAsync<MeResponse>("/api/v1/me");
        if (me.Roles.Contains("automation_admin"))
        {
            return;
        }

        var personId = await AutomationAdmin.PersonIdAsync();
        var response = await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "automation_admin", personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<WorkItemDto> CreateItemAsync(string type, string title, int priority)
    {
        var response = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title, priority });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
    }

    private static object Rule(string key, string type, object filter, int everyMinutes = 15) => new
    {
        key,
        name = "Nudge P2s",
        typeKey = type,
        triggers = OnSchedule,
        schedule = new { everyMinutes, filter },
        actions = new object[] { new { kind = "SetFields", assignments = new { description = "Nudged" } } },
    };

    [Fact]
    public async Task Scheduled_rules_act_on_matching_items_once_per_change()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var key = Unique("nudge");

        // Relative times resolve when the rule runs; every item here was created less than a minute from now.
        var filter = new Dictionary<string, object>
        {
            ["and"] = new object[]
            {
                new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } },
                new Dictionary<string, object> { ["<"] = new object[] { new { var = "createdAt" }, new Dictionary<string, object> { ["fromNow"] = new object[] { 1, "minutes" } } } },
            },
        };
        var created = await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule(key, type, filter));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var saved = (await created.Content.ReadFromJsonAsync<AutomationRuleDto>(ApiClient.Json, Ct))!;
        Assert.Equal(15, saved.Schedule?.EveryMinutes);

        var match = await CreateItemAsync(type, "Waiting", 2);
        var other = await CreateItemAsync(type, "Low", 4);
        await DrainAsync();

        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Equal("Nudged", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{match.Id}")).Description);
        Assert.Null((await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{other.Id}")).Description);
        var run = Assert.Single((await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items);
        Assert.Equal((AutomationRule.ScheduledEvent, RunStatus.Succeeded, match.Id), (run.EventType, run.Status, run.WorkItemId));

        // Not due again yet; and once due, the rule's own change doesn't make it act again.
        Assert.Equal(0, await RunSchedulerAsync());
        await RewindSchedulesAsync();
        Assert.Equal(0, await RunSchedulerAsync());

        // A person's change does.
        var etag = (await DeskManager.GetAsync($"/api/v1/work-items/{match.Id}")).Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"/api/v1/work-items/{match.Id}", """{"description":"Still waiting"}""", etag)).StatusCode);
        await DrainAsync();
        await RewindSchedulesAsync();
        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Equal("Nudged", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{match.Id}")).Description);
        Assert.Equal(2, (await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items.Count);
    }

    [Fact]
    public async Task Repeating_rules_act_again_on_unchanged_items_once_the_interval_passes()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var key = Unique("repeat");
        var filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } };
        var rule = new
        {
            key,
            name = "Daily nudge",
            typeKey = type,
            triggers = OnSchedule,
            schedule = new { everyMinutes = 15, filter, repeatEveryMinutes = 1440 },
            actions = new object[] { new { kind = "SetFields", assignments = new { description = "Nudged" } } },
        };
        var created = await AutomationAdmin.PostAsync("/api/v1/automation/rules", rule);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1440, (await created.Content.ReadFromJsonAsync<AutomationRuleDto>(ApiClient.Json, Ct))!.Schedule?.RepeatEveryMinutes);
        var item = await CreateItemAsync(type, "Waiting", 2);
        await DrainAsync();

        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();

        // Due again, but within the repeat interval: nothing.
        await RewindSchedulesAsync();
        Assert.Equal(0, await RunSchedulerAsync());

        // A day after its last run, the unchanged item is acted on again.
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
            await db.Runs.Where(r => r.WorkItemId == item.Id).ExecuteUpdateAsync(r => r.SetProperty(x => x.FinishedAt, x => x.FinishedAt!.Value.AddDays(-2)), Ct);
        }

        await RewindSchedulesAsync();
        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Equal(2, (await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items.Count);

        // The interval is checked.
        var tooOften = await AutomationAdmin.PostAsync("/api/v1/automation/rules", rule with { key = Unique("often"), schedule = new { everyMinutes = 60, filter, repeatEveryMinutes = 30 } });
        Assert.Equal(HttpStatusCode.BadRequest, tooOften.StatusCode);
    }

    [Fact]
    public async Task A_delivery_another_instance_is_starting_is_skipped_until_the_next_turn()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var key = Unique("locked");
        var filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } };
        Assert.Equal(HttpStatusCode.Created, (await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule(key, type, filter))).StatusCode);
        Guid ruleId;
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            ruleId = await scope.ServiceProvider.GetRequiredService<AutomationDbContext>().Rules.Where(r => r.Key == key).Select(r => r.Id).SingleAsync(Ct);
        }

        var item = await CreateItemAsync(type, "Waiting", 2);
        await DrainAsync();

        // Stands in for another instance between its due check and recording its run (the handler's lock space).
        await using var other = new NpgsqlConnection(_postgres.ConnectionString);
        await other.OpenAsync(Ct);
        await using (var hold = new NpgsqlCommand("SELECT pg_advisory_lock(4281684, hashtext(@key))", other))
        {
            hold.Parameters.AddWithValue("key", $"{ruleId:N}:{item.Id:N}");
            await hold.ExecuteScalarAsync(Ct);
        }

        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Null((await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Description);
        Assert.Empty((await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items);

        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", other))
        {
            await release.ExecuteScalarAsync(Ct);
        }

        await RewindSchedulesAsync();
        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Equal("Nudged", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Description);
    }

    [Fact]
    public async Task Rules_reacting_to_a_scheduled_change_do_not_make_it_act_again()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var key = Unique("chain");
        var filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } };
        Assert.Equal(HttpStatusCode.Created, (await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule(key, type, filter))).StatusCode);

        // Reacts to the scheduled rule's change with one of its own, after the scheduled run finished.
        var follow = await AutomationAdmin.PostAsync("/api/v1/automation/rules", new
        {
            key = Unique("follow"),
            name = "Tag nudged items",
            typeKey = type,
            triggers = OnUpdated,
            condition = new Dictionary<string, object> { ["=="] = new object[] { new { var = "description" }, "Nudged" } },
            actions = new object[] { new { kind = "SetFields", assignments = new { title = "Nudged item" } } },
        });
        Assert.Equal(HttpStatusCode.Created, follow.StatusCode);

        var item = await CreateItemAsync(type, "Waiting", 2);
        await DrainAsync();
        Assert.Equal(1, await RunSchedulerAsync());
        await DrainAsync();
        Assert.Equal("Nudged item", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Title);

        await RewindSchedulesAsync();
        Assert.Equal(0, await RunSchedulerAsync());
    }

    [Fact]
    public async Task Queued_items_are_rechecked_before_the_rule_acts()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var key = Unique("recheck");
        var filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } };
        Assert.Equal(HttpStatusCode.Created, (await AutomationAdmin.PostAsync("/api/v1/automation/rules", Rule(key, type, filter))).StatusCode);

        var item = await CreateItemAsync(type, "Waiting", 2);
        await DrainAsync();
        Assert.Equal(1, await RunSchedulerAsync());

        // Someone fixes the item before the queued message is handled.
        var etag = (await DeskManager.GetAsync($"/api/v1/work-items/{item.Id}")).Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"priority":3}""", etag)).StatusCode);
        await DrainAsync();

        Assert.Null((await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Description);
        Assert.Empty((await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?ruleKey={key}")).Items);
    }

    [Fact]
    public async Task Scheduled_rules_are_validated()
    {
        _postgres.SkipIfUnavailable();
        await GrantAutomationAdminAsync();
        var type = await CreateTypeAsync();
        var filter = new Dictionary<string, object> { ["=="] = new object[] { new { var = "priority" }, 2 } };
        var actions = new object[] { new { kind = "SetFields", assignments = new { description = "x" } } };

        async Task<string> RejectedAsync(object rule)
        {
            var response = await AutomationAdmin.PostAsync("/api/v1/automation/rules", rule);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, body);
            return body;
        }

        Assert.Contains("schedule.everyMinutes", await RejectedAsync(Rule(Unique("fast"), type, filter, everyMinutes: 5)), StringComparison.Ordinal);
        Assert.Contains("schedule.filter", await RejectedAsync(Rule(Unique("secret"), type, new Dictionary<string, object> { ["=="] = new object[] { new { var = "description" }, "x" } })), StringComparison.Ordinal);
        // Schedules can't search what tickets say or who raised them: the run log would reveal the matches.
        Assert.Contains("schedule.filter", await RejectedAsync(Rule(Unique("probe"), type, new Dictionary<string, object> { ["in"] = new object[] { "merger", new { var = "title" } } })), StringComparison.Ordinal);
        Assert.Contains("schedule.filter", await RejectedAsync(Rule(Unique("who"), type, new Dictionary<string, object> { ["=="] = new object[] { new { var = "requesterId" }, Guid.NewGuid() } })), StringComparison.Ordinal);
        Assert.Contains("\"schedule\"", await RejectedAsync(new { key = Unique("nosched"), name = "No schedule", typeKey = type, triggers = OnSchedule, actions }), StringComparison.Ordinal);
        Assert.Contains("\"triggers\"", await RejectedAsync(new { key = Unique("mixed"), name = "Mixed", typeKey = type, triggers = Mixed, schedule = new { everyMinutes = 60, filter }, actions }), StringComparison.Ordinal);
        Assert.Contains("\"condition\"", await RejectedAsync(new { key = Unique("cond"), name = "Condition", typeKey = type, triggers = OnSchedule, schedule = new { everyMinutes = 60, filter }, condition = new { var = "x" }, actions }), StringComparison.Ordinal);
        Assert.Contains("\"schedule\"", await RejectedAsync(new { key = Unique("evented"), name = "Evented", typeKey = type, triggers = OnCreated, schedule = new { everyMinutes = 60, filter }, actions }), StringComparison.Ordinal);
    }
}
