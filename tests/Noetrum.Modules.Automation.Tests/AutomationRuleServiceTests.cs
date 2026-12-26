using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Automation.Tests;

/// <summary>Rule management against EF InMemory. Row versions are covered by the Postgres integration tests.</summary>
public sealed class AutomationRuleServiceTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _services;
    private readonly AsyncServiceScope _scope;

    public AutomationRuleServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(_time)
            .AddDbContext<AutomationDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton<ITypeSchemaService, FakeSchemas>()
            .AddSingleton<Noetrum.Modules.Integrations.Contracts.IWebhookTargets, FakeWebhookTargets>()
            .AddSingleton<Noetrum.Modules.ServiceDesk.Contracts.IWorkItemFinder, FakeWorkItemFinder>()
            .AddSingleton(JsonLogicEvaluator.CreateDefault())
            .AddSingleton<AutomationEngine>()
            .AddScoped<AutomationRuleService>()
            .BuildServiceProvider();
        _scope = _services.CreateAsyncScope();
    }

    private AutomationRuleService Service => _scope.ServiceProvider.GetRequiredService<AutomationRuleService>();

    private AutomationEngine Engine => _scope.ServiceProvider.GetRequiredService<AutomationEngine>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    private static readonly AutomationActionDto SetP2 = new(ActionKind.SetFields, Assignments: new JsonObject { ["priority"] = 2 });

    private static CreateAutomationRuleRequest Rule(string key = "escalate_p1", string typeKey = "incident", AutomationActionDto[]? actions = null, string[]? triggers = null, JsonObject? condition = null) =>
        new(key, "Escalate P1", typeKey, triggers ?? ["workitem.created", "workitem.updated"], actions ?? [SetP2], condition ?? Json("""{"==": [{"var": "priority"}, 1]}"""));

    [Fact]
    public async Task Scheduled_rules_keep_their_schedule_and_switching_to_events_drops_it()
    {
        var schedule = new AutomationScheduleDto(60, Json("""{"<": [{"var": "updatedAt"}, {"ago": [3, "days"]}]}"""));
        var created = await Service.CreateAsync(Rule("nudge", triggers: ["schedule"]) with { Condition = null, Schedule = schedule }, Ct);
        Assert.True(created.IsSuccess, string.Join(" ", created.Error?.Errors.SelectMany(e => e.Value) ?? []));
        Assert.Equal(60, created.Value!.Rule.Schedule?.EveryMinutes);
        Assert.Equal(schedule.Filter.ToJsonString(), created.Value.Rule.Schedule?.Filter.ToJsonString());

        var updated = await Service.UpdateAsync("nudge", new UpdateAutomationRuleRequest("Nudge", "incident", ["workitem.created"], [SetP2]), EntityTag.Format(created.Value.Version), Ct);
        Assert.Null(updated.Value!.Rule.Schedule);
    }

    [Theory]
    [InlineData(10, """{"==": [{"var": "priority"}, 1]}""", "schedule.everyMinutes")]
    [InlineData(10081, """{"==": [{"var": "priority"}, 1]}""", "schedule.everyMinutes")]
    [InlineData(60, """{"==": [{"var": "description"}, "x"]}""", "schedule.filter")]
    public async Task Schedules_are_validated(int everyMinutes, string filter, string field)
    {
        var result = await Service.CreateAsync(Rule("nudge", triggers: ["schedule"]) with { Condition = null, Schedule = new AutomationScheduleDto(everyMinutes, Json(filter)) }, Ct);
        Assert.Contains(field, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Rules_are_created_listed_updated_and_deleted()
    {
        var created = await Service.CreateAsync(Rule() with { Description = "  Bumps P1s  ", Order = 5 }, Ct);
        await Service.CreateAsync(Rule("first") with { Order = 1 }, Ct);

        Assert.True(created.IsSuccess);
        Assert.Equal(("Bumps P1s", 5, true), (created.Value!.Rule.Description, created.Value.Rule.Order, created.Value.Rule.IsEnabled));
        Assert.Equal(["first", "escalate_p1"], (await Service.ListAsync(Ct)).Select(r => r.Key));

        var etag = EntityTag.Format(created.Value.Version);
        var updated = await Service.UpdateAsync("escalate_p1",
            new UpdateAutomationRuleRequest("Renamed", "security_incident", ["workitem.state_changed"], [new AutomationActionDto(ActionKind.SetStatus, Status: "in_progress")], IsEnabled: false),
            etag, Ct);
        Assert.Equal(("Renamed", "security_incident", false, ActionKind.SetStatus), (updated.Value!.Rule.Name, updated.Value.Rule.TypeKey, updated.Value.Rule.IsEnabled, updated.Value.Rule.Actions[0].Kind));
        Assert.Null(updated.Value.Rule.Condition);

        Assert.True((await Service.DeleteAsync("escalate_p1", EntityTag.Format(updated.Value.Version), Ct)).IsSuccess);
        Assert.Null(await Service.GetAsync("escalate_p1", Ct));
    }

    [Fact]
    public async Task Keys_are_unique_and_writes_need_an_etag()
    {
        await Service.CreateAsync(Rule(), Ct);
        var update = new UpdateAutomationRuleRequest("x", "incident", ["workitem.updated"], [SetP2]);

        var duplicate = await Service.CreateAsync(Rule(), Ct);
        var missing = await Service.UpdateAsync("escalate_p1", update, null, Ct);
        var stale = await Service.UpdateAsync("escalate_p1", update, "\"99\"", Ct);
        var unknown = await Service.DeleteAsync("nope", "\"0\"", Ct);

        Assert.Equal(AutomationErrorKind.Conflict, duplicate.Error?.Kind);
        Assert.Equal(AutomationErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(AutomationErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Equal(AutomationErrorKind.NotFound, unknown.Error?.Kind);
    }

    public static TheoryData<CreateAutomationRuleRequest, string> InvalidRules => new()
    {
        { Rule("Bad Key"), "key" },
        { Rule() with { Name = " " }, "name" },
        { Rule(triggers: []), "triggers" },
        { Rule(triggers: ["workitem.deleted"]), "triggers" },
        { Rule(triggers: ["workitem.updated", "workitem.updated"]), "triggers" },
        { Rule(actions: []), "actions" },
        { Rule(actions: [.. Enumerable.Repeat(SetP2, 11)]), "actions" },
        { Rule(typeKey: "server"), "typeKey" },
        { Rule(typeKey: "nope"), "typeKey" },
        { Rule(condition: Json("""{"bogus_op": [1]}""")), "condition" },
        { Rule(actions: [new(ActionKind.SetFields, Assignments: Json("""{"status": "closed"}"""))]), "actions[0].assignments" },
        { Rule(actions: [new(ActionKind.SetFields, Assignments: Json("""{"ext.Bad Key": 1}"""))]), "actions[0].assignments" },
        { Rule(actions: [new(ActionKind.SetFields, Assignments: Json("""{"title": {"bogus_op": []}}"""))]), "actions[0].assignments" },
        { Rule(actions: [new(ActionKind.SetFields)]), "actions[0].assignments" },
        { Rule(actions: [new(ActionKind.SetFields, Assignments: Json("""{"priority": 1}"""), Status: "x")]), "actions[0]" },
        { Rule(actions: [new(ActionKind.Assign)]), "actions[0].assignmentGroupId" },
        { Rule(actions: [new(ActionKind.Assign, AssigneeId: Guid.NewGuid())]), "actions[0]" },
        { Rule(actions: [new(ActionKind.SetStatus)]), "actions[0].status" },
        { Rule(actions: [new(ActionKind.CreateWorkItem, TypeKey: "work_item", Title: JsonValue.Create("x"))]), "actions[0].typeKey" },
        { Rule(actions: [new(ActionKind.CreateWorkItem, TypeKey: "task")]), "actions[0].title" },
        { Rule(actions: [new(ActionKind.CreateWorkItem, TypeKey: "task", Title: JsonValue.Create("x"), Priority: 9)]), "actions[0].priority" },
        { Rule(actions: [new(ActionKind.CreateWorkItem, TypeKey: "task", Title: JsonValue.Create("x"), Ext: Json("""{"Bad": 1}"""))]), "actions[0].ext" },
        { Rule(actions: [new((ActionKind)42)]), "actions[0]" },
        { Rule(actions: [new(ActionKind.AddNote, Visibility: "Public")]), "actions[0].body" },
        { Rule(actions: [new(ActionKind.AddNote, Body: JsonValue.Create("x"))]), "actions[0].visibility" },
        { Rule(actions: [new(ActionKind.AddNote, Body: JsonValue.Create("x"), Visibility: "public")]), "actions[0].visibility" },
        { Rule(actions: [new(ActionKind.AddNote, Body: Json("""{"bogus_op": []}"""), Visibility: "Public")]), "actions[0].body" },
        { Rule(actions: [new(ActionKind.AddNote, Body: JsonValue.Create("x"), Visibility: "Public", Status: "x")]), "actions[0]" },
        { Rule(actions: [new(ActionKind.Notify, Message: JsonValue.Create("x"))]), "actions[0].recipients" },
        { Rule(actions: [new(ActionKind.Notify, Recipients: [], Message: JsonValue.Create("x"))]), "actions[0].recipients" },
        { Rule(actions: [new(ActionKind.Notify, Recipients: [(NotifyRecipient)9], Message: JsonValue.Create("x"))]), "actions[0].recipients" },
        { Rule(actions: [new(ActionKind.Notify, Recipients: [NotifyRecipient.Requester])]), "actions[0].message" },
        { Rule(actions: [new(ActionKind.CallWebhook)]), "actions[0].webhookId" },
        { Rule(actions: [new(ActionKind.CallWebhook, WebhookId: Guid.NewGuid())]), "actions[0].webhookId" },
        { Rule(actions: [new(ActionKind.CallWebhook, WebhookId: FakeWebhookTargets.Active, Message: JsonValue.Create("x"))]), "actions[0]" },
    };

    [Fact]
    public async Task Note_notify_and_webhook_actions_are_saved_and_tested()
    {
        var actions = new AutomationActionDto[]
        {
            new(ActionKind.AddNote, Body: Json("""{"cat": ["Seen: ", {"var": "title"}]}"""), Visibility: "Public"),
            new(ActionKind.Notify, Recipients: [NotifyRecipient.Requester, NotifyRecipient.AssignmentGroup], Message: JsonValue.Create("We're on it")),
            new(ActionKind.CallWebhook, WebhookId: FakeWebhookTargets.Active),
        };
        Assert.True((await Service.CreateAsync(Rule(actions: actions), Ct)).IsSuccess);

        var tested = await Service.TestAsync(new AutomationTestRequest(Json("""{"title": "VPN down", "priority": 1}"""), RuleKey: "escalate_p1"), Engine, Ct);

        Assert.Equal([ActionKind.AddNote, ActionKind.Notify, ActionKind.CallWebhook], tested.Value!.Actions.Select(a => a.Kind));
        Assert.Equal(("Seen: VPN down", "Public"), (tested.Value.Actions[0].Effect["body"]!.GetValue<string>(), tested.Value.Actions[0].Effect["visibility"]!.GetValue<string>()));
        Assert.Equal(["Requester", "AssignmentGroup"], tested.Value.Actions[1].Effect["recipients"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal(FakeWebhookTargets.Active, tested.Value.Actions[2].Effect["webhookId"]!.GetValue<Guid>());
    }

    [Theory]
    [MemberData(nameof(InvalidRules))]
    public async Task Invalid_rules_are_rejected(CreateAutomationRuleRequest request, string errorField)
    {
        var result = await Service.CreateAsync(request, Ct);

        Assert.Equal(AutomationErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Rules_may_target_abstract_types_but_create_concrete_ones()
    {
        var result = await Service.CreateAsync(Rule(typeKey: "work_item", actions: [new(ActionKind.CreateWorkItem, TypeKey: "task", Title: JsonValue.Create("Follow up"))]), Ct);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Tests_show_what_a_rule_would_do_without_doing_it()
    {
        await Service.CreateAsync(Rule(actions: [SetP2, new(ActionKind.CreateWorkItem, TypeKey: "task", Title: Json("""{"cat": ["Review ", {"var": "title"}]}"""))]), Ct);
        var record = Json($$"""{"title": "VPN down", "priority": 1, "requesterId": "{{FakeWorkItems.Requester}}"}""");

        var matched = await Service.TestAsync(new AutomationTestRequest(record, RuleKey: "escalate_p1"), Engine, Ct);
        var unmatched = await Service.TestAsync(new AutomationTestRequest(Json("""{"priority": 3}"""), RuleKey: "escalate_p1"), Engine, Ct);

        Assert.True(matched.Value!.Matched);
        Assert.Equal(2, matched.Value.Actions[0].Effect["priority"]!.GetValue<int>());
        Assert.Equal(("Review VPN down", FakeWorkItems.Requester.ToString()), (matched.Value.Actions[1].Effect["title"]!.GetValue<string>(), matched.Value.Actions[1].Effect["requesterId"]!.GetValue<string>()));
        Assert.False(unmatched.Value!.Matched);
        Assert.Empty(await Service.ListRunsAsync(null, null, null, null, Ct) is { Value: { } page } ? page.Items : []);
    }

    [Fact]
    public async Task Tests_of_drafts_report_validation_and_evaluation_problems()
    {
        var record = Json("""{"priority": 1, "event_type": "x"}""");

        var invalidDraft = await Service.TestAsync(new AutomationTestRequest(record, Draft: Rule(triggers: [])), Engine, Ct);
        var eventFilter = await Service.TestAsync(new AutomationTestRequest(record, EventType: "workitem.state_changed", ToStatus: "closed",
            Draft: Rule(condition: Json("""{"==": [{"var": "event.toStatus"}, "closed"]}"""))), Engine, Ct);
        var badTitle = await Service.TestAsync(new AutomationTestRequest(record,
            Draft: Rule(actions: [new(ActionKind.CreateWorkItem, TypeKey: "task", Title: Json("""{"var": "missing"}"""))])), Engine, Ct);
        var badEvent = await Service.TestAsync(new AutomationTestRequest(record, EventType: "nope", RuleKey: "x"), Engine, Ct);
        var nothing = await Service.TestAsync(new AutomationTestRequest(record), Engine, Ct);

        Assert.Contains("draft.triggers", invalidDraft.Error!.Errors.Keys);
        Assert.True(eventFilter.Value!.Matched);
        Assert.Contains("title", Assert.Single(badTitle.Value!.Errors), StringComparison.Ordinal);
        Assert.Contains("eventType", badEvent.Error!.Errors.Keys);
        Assert.Contains("ruleKey", nothing.Error!.Errors.Keys);
    }

    [Fact]
    public async Task The_run_log_pages_newest_first_and_filters()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
        var item = Guid.NewGuid();
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            db.Runs.Add(new AutomationRun(Guid.CreateVersion7(_time.GetUtcNow()), Guid.NewGuid(), i == 2 ? "other" : "escalate_p1", Guid.NewGuid(), "workitem.updated", item, 1, _time.GetUtcNow()));
        }

        await db.SaveChangesAsync(Ct);

        var first = (await Service.ListRunsAsync(null, null, null, 2, Ct)).Value!;
        var second = (await Service.ListRunsAsync(null, null, first.NextBefore, 2, Ct)).Value!;
        var filtered = (await Service.ListRunsAsync("escalate_p1", item, null, null, Ct)).Value!;
        var tooMany = await Service.ListRunsAsync(null, null, null, 101, Ct);

        Assert.Equal(["other", "escalate_p1"], first.Items.Select(r => r.RuleKey));
        Assert.Single(second.Items);
        Assert.Null(second.NextBefore);
        Assert.Equal(2, filtered.Items.Count);
        Assert.Contains("limit", tooMany.Error!.Errors.Keys);
    }
}
