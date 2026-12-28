using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Tests;

public sealed class AutomationOutboxHandlerTests : IAsyncDisposable
{
    private readonly FakeWorkItems _items = new();
    private readonly AutomationOptions _options = new();
    private readonly ServiceProvider _services;

    public AutomationOutboxHandlerTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero)))
            .AddDbContext<AutomationDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton<IWorkItemAutomation>(_items)
            .AddSingleton<IWorkItemFinder, FakeWorkItemFinder>()
            .AddSingleton<ITypeSchemaService, FakeSchemas>()
            .AddSingleton(new AutomationEngine(JsonLogicEvaluator.CreateDefault()))
            .AddSingleton<IOptionsMonitor<AutomationOptions>>(new StaticOptions(_options))
            .AddScoped<AutomationOutboxHandler>()
            .BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task AddRuleAsync(string key, string typeKey, string? condition, string trigger = WorkItemEvents.Updated, int order = 0, bool enabled = true, params AutomationActionDto[] actions)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AutomationDbContext>();
        db.Rules.Add(new AutomationRule(Guid.NewGuid(), key, key, typeKey)
        {
            Triggers = [trigger],
            Condition = condition is null ? null : JsonNode.Parse(condition)!.AsObject(),
            Actions = AutomationEngine.WriteActions(actions),
            Order = order,
            IsEnabled = enabled,
        });
        await db.SaveChangesAsync(Ct);
    }

    private static OutboxMessage Message(Guid itemId, string type = WorkItemEvents.Updated, EventCause? cause = null, Guid? id = null)
    {
        var payload = new JsonObject { ["id"] = itemId.ToString(), ["typeKey"] = "incident", ["changedFields"] = new JsonArray("priority") };
        if (cause is not null)
        {
            payload["cause"] = new JsonObject { ["automationRule"] = cause.AutomationRule, ["depth"] = cause.Depth };
        }

        return new OutboxMessage(id ?? Guid.NewGuid(), type, payload.ToJsonString(), DateTimeOffset.UnixEpoch);
    }

    private async Task HandleAsync(OutboxMessage message)
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AutomationOutboxHandler>().HandleAsync(message, Ct);
    }

    private async Task<List<AutomationRun>> RunsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AutomationDbContext>().Runs.AsNoTracking().OrderBy(r => r.StartedAt).ThenBy(r => r.RuleKey).ToListAsync(Ct);
    }

    private static AutomationActionDto SetPriority(int priority) => new(ActionKind.SetFields, Assignments: new JsonObject { ["priority"] = priority });

    private static readonly string P1 = """{"==": [{"var": "priority"}, 1]}""";

    [Fact]
    public void Handles_only_work_item_events()
    {
        using var scope = _services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<AutomationOutboxHandler>();

        Assert.True(handler.CanHandle(WorkItemEvents.StateChanged));
        Assert.False(handler.CanHandle("person.updated"));
    }

    [Fact]
    public async Task Matching_rules_run_their_actions_as_the_rule_one_step_deeper()
    {
        var id = _items.Add("incident", """{"priority": 1, "title": "VPN down"}""");
        await AddRuleAsync("escalate", "incident", P1, actions: [SetPriority(2), new AutomationActionDto(ActionKind.SetStatus, Status: "in_progress")]);

        await HandleAsync(Message(id));

        Assert.Equal(2, _items.Updates.Count);
        Assert.All(_items.Updates, u => Assert.Equal(new EventCause("escalate", 1, "escalate"), u.Cause));
        var run = Assert.Single(await RunsAsync());
        Assert.Equal((RunStatus.Succeeded, 2, 1), (run.Status, run.CompletedActions, run.Depth));
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task Notes_notifications_and_webhook_calls_are_sent_once_with_the_rule_as_cause()
    {
        var id = _items.Add("incident", """{"priority": 1, "title": "VPN down"}""");
        var webhook = Guid.NewGuid();
        await AddRuleAsync("tell", "incident", P1, actions:
        [
            new AutomationActionDto(ActionKind.AddNote, Body: JsonNode.Parse("""{"cat": ["Escalated: ", {"var": "title"}]}"""), Visibility: "Internal"),
            new AutomationActionDto(ActionKind.Notify, Recipients: [NotifyRecipient.Assignee, NotifyRecipient.Assignee], Message: JsonValue.Create("P1 raised")),
            new AutomationActionDto(ActionKind.CallWebhook, WebhookId: webhook),
        ]);

        var message = Message(id);
        await HandleAsync(message);
        await HandleAsync(message);

        var note = Assert.Single(_items.Notes);
        Assert.Equal((id, "Escalated: VPN down", "Internal", new EventCause("tell", 1, "tell")), (note.Id, note.Body, note.Visibility, note.Cause));

        await using var scope = _services.CreateAsyncScope();
        var queued = await scope.ServiceProvider.GetRequiredService<AutomationDbContext>().OutboxMessages.AsNoTracking().OrderBy(m => m.Type).ToListAsync(Ct);
        Assert.Equal([AutomationEvents.Notify, AutomationEvents.Webhook], queued.Select(m => m.Type));
        var notify = JsonNode.Parse(queued[0].Payload)!;
        Assert.Equal("P1 raised", notify["message"]!.GetValue<string>());
        Assert.Equal("tell", notify["ruleName"]!.GetValue<string>());
        Assert.Equal(["Assignee"], notify["recipients"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal("tell", notify["cause"]!["automationRule"]!.GetValue<string>());
        var call = JsonNode.Parse(queued[1].Payload)!;
        Assert.Equal(webhook, call["webhookId"]!.GetValue<Guid>());
        Assert.Equal(id, call["id"]!.GetValue<Guid>());
        Assert.Empty(_items.Updates);
        Assert.Equal((RunStatus.Succeeded, 3), Assert.Single(await RunsAsync()) is var run ? (run.Status, run.CompletedActions) : default);
    }

    [Fact]
    public async Task Every_run_adds_its_own_notes_when_the_clock_has_gone_back()
    {
        // Ids are consecutive while the clock is behind the last one issued, so neighbouring runs have neighbouring ids.
        OrderedIds.Next(new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await AddRuleAsync("two_notes", "incident", null, actions:
        [
            new AutomationActionDto(ActionKind.AddNote, Body: "First", Visibility: "Internal"),
            new AutomationActionDto(ActionKind.AddNote, Body: "Second", Visibility: "Internal"),
        ]);
        var items = Enumerable.Range(0, 5).Select(_ => _items.Add("incident", "{}")).ToList();

        foreach (var item in items)
        {
            await HandleAsync(Message(item));
        }

        Assert.Equal(items.SelectMany(i => new[] { (i, "First"), (i, "Second") }), _items.Notes.Select(n => (n.Id, n.Body)));
        Assert.Equal(_items.Notes.Select(n => n.NoteId).Order(), _items.Notes.Select(n => n.NoteId));
    }

    [Fact]
    public async Task Notes_and_messages_that_evaluate_to_nothing_fail_the_run()
    {
        var id = _items.Add("incident", """{"priority": 1, "title": "VPN down"}""");
        await AddRuleAsync("blank", "incident", P1, actions:
        [
            new AutomationActionDto(ActionKind.Notify, Recipients: [NotifyRecipient.Requester], Message: JsonNode.Parse("""{"var": "missing"}""")),
        ]);

        await HandleAsync(Message(id));

        var run = Assert.Single(await RunsAsync());
        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Contains("message must evaluate to non-empty text", run.Detail, StringComparison.Ordinal);
        await using var scope = _services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<AutomationDbContext>().OutboxMessages.ToListAsync(Ct));
    }

    [Fact]
    public async Task Rules_apply_to_derived_types_and_not_to_others()
    {
        var security = _items.Add("security_incident", """{"priority": 1}""");
        var task = _items.Add("task", """{"priority": 1}""");
        await AddRuleAsync("all_work", "work_item", P1, actions: SetPriority(2));
        await AddRuleAsync("incidents", "incident", null, order: 1, actions: new AutomationActionDto(ActionKind.SetStatus, Status: "in_progress"));

        await HandleAsync(Message(security));
        await HandleAsync(Message(task));

        var runs = await RunsAsync();
        Assert.Equal(["all_work", "incidents"], runs.Where(r => r.WorkItemId == security).Select(r => r.RuleKey).Order());
        Assert.Equal(["all_work"], runs.Where(r => r.WorkItemId == task).Select(r => r.RuleKey));
    }

    [Fact]
    public async Task Later_rules_see_earlier_rules_changes()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("first", "incident", P1, order: 1, actions: SetPriority(2));
        await AddRuleAsync("second", "incident", P1, order: 2, actions: SetPriority(3));

        await HandleAsync(Message(id));

        Assert.Equal(["first"], (await RunsAsync()).Select(r => r.RuleKey));
    }

    [Fact]
    public async Task Non_matching_disabled_and_untriggered_rules_do_nothing()
    {
        var id = _items.Add("incident", """{"priority": 3}""");
        await AddRuleAsync("p1_only", "incident", P1, actions: SetPriority(2));
        await AddRuleAsync("disabled", "incident", null, enabled: false, actions: SetPriority(2));
        await AddRuleAsync("on_create", "incident", null, trigger: WorkItemEvents.Created, actions: SetPriority(2));

        await HandleAsync(Message(id));

        Assert.Empty(_items.Updates);
        Assert.Empty(await RunsAsync());
    }

    [Fact]
    public async Task A_rule_ignores_its_own_changes()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("escalate", "incident", null, actions: SetPriority(2));

        await HandleAsync(Message(id, cause: new EventCause("escalate", 1)));

        Assert.Empty(_items.Updates);
        Assert.Empty(await RunsAsync());
    }

    [Fact]
    public async Task The_loop_guard_stops_chains_deeper_than_the_limit()
    {
        _options.MaxChainDepth = 2;
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("ping", "incident", null, actions: SetPriority(2));

        await HandleAsync(Message(id, cause: new EventCause("pong", 1)));
        await HandleAsync(Message(id, cause: new EventCause("pong", 2)));

        var runs = await RunsAsync();
        Assert.Equal([RunStatus.Succeeded, RunStatus.Skipped], runs.Select(r => r.Status));
        Assert.Equal([2, 3], runs.Select(r => r.Depth));
        Assert.Contains("loop guard", runs[1].Detail, StringComparison.Ordinal);
        Assert.Single(_items.Updates);
        Assert.Equal(new EventCause("ping", 2, "pong"), _items.Updates[0].Cause);
    }

    [Fact]
    public async Task Conditions_that_fail_to_evaluate_block_the_actions()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("broken", "incident", """{"bogus_op": [1]}""", actions: SetPriority(2));

        await HandleAsync(Message(id));

        var run = Assert.Single(await RunsAsync());
        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Contains("condition failed", run.Detail, StringComparison.Ordinal);
        Assert.Empty(_items.Updates);
    }

    [Fact]
    public async Task A_rejected_action_fails_the_run_and_stops_its_remaining_actions()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        _items.UpdateErrors.Enqueue(["status: Can't move from 'new' to 'closed'."]);
        await AddRuleAsync("close", "incident", null, actions: [new AutomationActionDto(ActionKind.SetStatus, Status: "closed"), SetPriority(5)]);

        await HandleAsync(Message(id));

        var run = Assert.Single(await RunsAsync());
        Assert.Equal((RunStatus.Failed, 0), (run.Status, run.CompletedActions));
        Assert.Contains("Action 1 failed: status: Can't move", run.Detail, StringComparison.Ordinal);
        Assert.Empty(_items.Updates);
    }

    [Fact]
    public async Task Redelivered_messages_dont_repeat_finished_runs()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("escalate", "incident", null, actions: SetPriority(2));
        var message = Message(id);

        await HandleAsync(message);
        await HandleAsync(message);

        Assert.Single(_items.Updates);
        Assert.Single(await RunsAsync());
    }

    [Fact]
    public async Task A_conflict_mid_run_is_resumed_on_redelivery()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("two_steps", "incident", null, actions: [SetPriority(2), new AutomationActionDto(ActionKind.SetStatus, Status: "in_progress")]);
        var message = Message(id);
        var conflicting = new ConflictOnSecondUpdate(_items);

        await using (var scope = _services.CreateAsyncScope())
        {
            var handler = ActivatorUtilities.CreateInstance<AutomationOutboxHandler>(scope.ServiceProvider, conflicting);
            await Assert.ThrowsAsync<AutomationRetryException>(() => handler.HandleAsync(message, Ct));
        }

        var interrupted = Assert.Single(await RunsAsync());
        Assert.Equal((RunStatus.Running, 1), (interrupted.Status, interrupted.CompletedActions));

        await HandleAsync(message);

        var finished = Assert.Single(await RunsAsync());
        Assert.Equal((RunStatus.Succeeded, 2), (finished.Status, finished.CompletedActions));
        Assert.Equal(["priority", "status"], _items.Updates.Select(u => u.Patch.First().Key));
    }

    [Fact]
    public async Task Create_actions_make_items_for_the_same_requester_and_log_their_ids()
    {
        var id = _items.Add("incident", """{"priority": 1, "title": "VPN down"}""");
        await AddRuleAsync("follow_up", "incident", null, trigger: WorkItemEvents.Created,
            actions: new AutomationActionDto(ActionKind.CreateWorkItem, TypeKey: "task", Title: JsonNode.Parse("""{"cat": ["Check ", {"var": "title"}]}""")));

        await HandleAsync(Message(id, WorkItemEvents.Created));

        var (request, cause) = Assert.Single(_items.Creates);
        Assert.Equal(("task", "Check VPN down", FakeWorkItems.Requester), (request.TypeKey, request.Title, request.RequesterId));
        Assert.Equal(new EventCause("follow_up", 1, "follow_up"), cause);
        Assert.Contains("created work item", Assert.Single(await RunsAsync()).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_runs_when_automation_is_disabled_or_the_message_is_unusable()
    {
        var id = _items.Add("incident", """{"priority": 1}""");
        await AddRuleAsync("escalate", "incident", null, actions: SetPriority(2));

        _options.Enabled = false;
        await HandleAsync(Message(id));
        _options.Enabled = true;
        await HandleAsync(new OutboxMessage(Guid.NewGuid(), WorkItemEvents.Updated, "{}", DateTimeOffset.UnixEpoch));
        await HandleAsync(Message(Guid.NewGuid()));

        Assert.Empty(_items.Updates);
        Assert.Empty(await RunsAsync());
    }

    private sealed class StaticOptions(AutomationOptions value) : IOptionsMonitor<AutomationOptions>
    {
        public AutomationOptions CurrentValue => value;

        public AutomationOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<AutomationOptions, string?> listener) => null;
    }

    /// <summary>Delegates to the fake but reports a conflict on the second update.</summary>
    private sealed class ConflictOnSecondUpdate(FakeWorkItems inner) : IWorkItemAutomation
    {
        private int _updates;

        public Task<WorkItemSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

        public Task<NoteSnapshot?> GetNoteAsync(Guid noteId, CancellationToken cancellationToken) => inner.GetNoteAsync(noteId, cancellationToken);

        public Task<WorkItemCommandResult> UpdateAsync(Guid id, JsonObject patch, EventCause cause, CancellationToken cancellationToken) =>
            ++_updates == 2 ? Task.FromResult(new WorkItemCommandResult(id, [], IsConflict: true)) : inner.UpdateAsync(id, patch, cause, cancellationToken);

        public Task<WorkItemCommandResult> CreateAsync(AutomationWorkItemRequest request, EventCause cause, CancellationToken cancellationToken) =>
            inner.CreateAsync(request, cause, cancellationToken);

        public Task<WorkItemCommandResult> AddNoteAsync(Guid id, Guid noteId, string body, string visibility, EventCause cause, CancellationToken cancellationToken) =>
            inner.AddNoteAsync(id, noteId, body, visibility, cause, cancellationToken);
    }
}
