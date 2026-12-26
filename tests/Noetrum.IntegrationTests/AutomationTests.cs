using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Access;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Automation end to end against real Postgres: rules react to outbox events, act as the rule (audited as such),
/// log their runs, and the loop guard stops rules that keep triggering each other.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class AutomationTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public AutomationTests(PostgresFixture postgres)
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

    // Automation Admin is privileged, so it can't come from an IdP group: it's a time-bound role assignment.
    private ApiClient AutomationAdmin => new(_http!, "automation-admin");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Agent => new(_http!, "agent-1", "itsm-agents");

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private static readonly string[] OnCreated = ["workitem.created"];

    private static readonly string[] OnUpdated = ["workitem.updated"];

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private OutboxDispatcher Dispatcher => _factory!.Services.GetRequiredService<OutboxDispatcher>();

    // Bounded so a loop that never settles fails the test instead of hanging it.
    private async Task DrainAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            if (await Dispatcher.DispatchBatchAsync(Ct) == 0)
            {
                return;
            }
        }

        Assert.Fail("The outbox never drained.");
    }

    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("auto");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Automated", parentKey = "incident" })).StatusCode);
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

    private async Task AddRuleAsync(object rule)
    {
        await GrantAutomationAdminAsync();
        var response = await AutomationAdmin.PostAsync("/api/v1/automation/rules", rule);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<WorkItemDto> CreateItemAsync(string type, string title, int priority)
    {
        var response = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title, priority });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Rules_act_after_the_save_as_the_rule_and_log_their_runs()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await AddRuleAsync(new
        {
            key = "escalate_urgent",
            name = "Escalate urgent incidents",
            typeKey = type,
            triggers = OnCreated,
            condition = System.Text.Json.Nodes.JsonNode.Parse("""{"<=": [{"var": "priority"}, 2]}"""),
            actions = new object[]
            {
                new { kind = "SetFields", assignments = System.Text.Json.Nodes.JsonNode.Parse("""{"priority": 1, "title": {"cat": ["[URGENT] ", {"var": "title"}]}}""") },
                new { kind = "SetStatus", status = "in_progress" },
                new { kind = "CreateWorkItem", typeKey = "task", title = System.Text.Json.Nodes.JsonNode.Parse("""{"cat": ["Post-incident review: ", {"var": "number"}]}""") },
            },
        });

        var urgent = await CreateItemAsync(type, "Email is down", 2);
        var routine = await CreateItemAsync(type, "Mouse is squeaky", 4);
        await DrainAsync();

        var updated = await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{urgent.Id}");
        Assert.Equal((1, "[URGENT] Email is down", "in_progress"), (updated.Priority, updated.Title, updated.Status));
        Assert.Equal(4, (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{routine.Id}")).Priority);

        var runs = await AutomationAdmin.GetJsonAsync<AutomationRunPage>("/api/v1/automation/runs?ruleKey=escalate_urgent");
        var run = Assert.Single(runs.Items);
        Assert.Equal((RunStatus.Succeeded, 3, urgent.Id), (run.Status, run.CompletedActions, run.WorkItemId));
        var taskId = Guid.Parse(run.Detail!.Split("created work item ")[1].TrimEnd('.'));
        var task = await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{taskId}");
        Assert.Equal(($"Post-incident review: {urgent.Number}", urgent.Requester.Id), (task.Title, task.Requester.Id));

        var audit = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=servicedesk.work_item&entityId={urgent.Id}");
        Assert.Contains(audit.Items, e => e.ActorId == "automation:escalate_urgent" && e.ActorKind == AuditActorKind.Automation && e.Changes.Any(c => c.Path == "priority"));
    }

    [Fact]
    public async Task The_loop_guard_stops_rules_that_keep_triggering_each_other()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        foreach (var (key, from, to) in new[] { ("ping", "ping", "pong"), ("pong", "pong", "ping") })
        {
            await AddRuleAsync(new
            {
                key,
                name = key,
                typeKey = type,
                triggers = OnUpdated,
                condition = System.Text.Json.Nodes.JsonNode.Parse($$"""{"==": [{"var": "title"}, "{{from}}"]}"""),
                actions = new object[] { new { kind = "SetFields", assignments = new { title = to } } },
            });
        }

        var item = await CreateItemAsync(type, "start", 3);
        var etag = (await DeskManager.GetAsync($"/api/v1/work-items/{item.Id}")).Headers.ETag!.ToString();
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"title":"ping"}""", etag)).StatusCode);
        await DrainAsync();

        // The person's change: ping sets "pong", then pong (seeing that) sets "ping" — both step 1. Each later
        // change is one step deeper and never re-triggers the rule that made it, until step 4 is stopped.
        var runs = (await AutomationAdmin.GetJsonAsync<AutomationRunPage>($"/api/v1/automation/runs?workItemId={item.Id}")).Items.Reverse().ToList();
        Assert.Equal(
            [("ping", 1, RunStatus.Succeeded), ("pong", 1, RunStatus.Succeeded), ("ping", 2, RunStatus.Succeeded), ("pong", 3, RunStatus.Succeeded), ("ping", 4, RunStatus.Skipped)],
            runs.Select(r => (r.RuleKey, r.Depth, r.Status)));
        Assert.Equal("ping", (await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}")).Title);
    }

    [Fact]
    public async Task A_rule_whose_action_is_rejected_fails_without_changing_the_item()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await AddRuleAsync(new
        {
            key = "close_now",
            name = "Close immediately",
            typeKey = type,
            triggers = OnCreated,
            actions = new object[] { new { kind = "SetFields", assignments = new { title = "Changed" } }, new { kind = "SetStatus", status = "on_hold" }, new { kind = "SetStatus", status = "closed" } },
        });

        var item = await CreateItemAsync(type, "Original", 3);
        await DrainAsync();

        var run = Assert.Single((await AutomationAdmin.GetJsonAsync<AutomationRunPage>("/api/v1/automation/runs?ruleKey=close_now")).Items);
        Assert.Equal((RunStatus.Failed, 2), (run.Status, run.CompletedActions));
        Assert.Contains("Action 3 failed", run.Detail, StringComparison.Ordinal);
        var stored = await DeskManager.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{item.Id}");
        Assert.Equal(("Changed", "on_hold"), (stored.Title, stored.Status));
    }

    [Fact]
    public async Task Automation_is_managed_by_automation_admins_with_etags()
    {
        _postgres.SkipIfUnavailable();
        var rule = new { key = Unique("managed"), name = "Managed", typeKey = "incident", triggers = OnCreated, actions = new object[] { new { kind = "SetStatus", status = "in_progress" } } };

        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync("/api/v1/automation/rules", rule)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync("/api/v1/automation/runs")).StatusCode);
        // Configuration admins edit form rules but not automation, which acts beyond their access to ticket data.
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigAdmin.PostAsync("/api/v1/automation/rules", rule)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigAdmin.PostAsync("/api/v1/automation/rules/test", new { record = new { title = "x" }, ruleKey = rule.key })).StatusCode);
        await AddRuleAsync(rule);

        var read = await AutomationAdmin.GetAsync($"/api/v1/automation/rules/{rule.key}");
        var update = new { name = "Disabled", typeKey = "incident", triggers = OnCreated, actions = rule.actions, isEnabled = false };
        var updated = await AutomationAdmin.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/automation/rules/{rule.key}", update, read.Headers.ETag!.ToString());
        var stale = await AutomationAdmin.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/automation/rules/{rule.key}", update, read.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.False((await updated.Content.ReadFromJsonAsync<AutomationRuleDto>(ApiClient.Json, Ct))!.IsEnabled);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AutomationAdmin.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/automation/rules/{rule.key}", null, updated.Headers.ETag!.ToString())).StatusCode);

        var audit = await Auditor.GetJsonAsync<AuditPage>("/api/v1/audit?entityType=automation.rule");
        Assert.Contains(audit.Items, e => e.Changes.Any(c => c.Path == "key" && c.New?.ToString() == rule.key));
    }
}
