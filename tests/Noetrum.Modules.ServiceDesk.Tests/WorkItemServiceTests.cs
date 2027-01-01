using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Tests;

/// <summary>Service rules against EF InMemory. Row versions and SQL behaviour are covered by the Postgres integration tests.</summary>
public sealed class WorkItemServiceTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new(Actors.Now);
    private readonly FakeIdentity _identity = new();
    private readonly FakeTypeSchemaService _schemas = new();
    private readonly FakeSystemSettings _settings = new();
    private readonly ServiceProvider _services;

    public WorkItemServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton<ICurrentCaller>(_identity)
            .AddSingleton<ICurrentPerson>(_identity)
            .AddSingleton<IDirectory>(new FakeDirectory())
            .AddSingleton<ITypeSchemaService>(_schemas)
            .AddSingleton<ISearchFieldCatalog, FakeSearchFieldCatalog>()
            .AddSingleton<IValueListReader>(new FakeValueListReader())
            .AddSingleton<ISystemSettings>(_settings)
            .AddOptions()
            .AddScoped<IAttachmentStore, DatabaseAttachmentStore>()
            .AddOptions()
            .AddDbContext<ServiceDeskDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton<IContactDirectory>(new FakeContactDirectory())
            .AddSingleton<IPersonPermissions>(new FakePersonPermissions())
            .AddScoped<ApprovalStarter>()
            .AddScoped<TeamAssigner>()
            .AddScoped<WorkItemService>()
            .AddScoped<IWorkItemAutomation, WorkItemAutomation>()
            .BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string ETag(VersionedWorkItem item) => EntityTag.Format(item.Version);

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    // A fresh scope per call, like one HTTP request each.
    private async Task<T> As<T>(Actor actor, Func<WorkItemService, Task<T>> action)
    {
        _identity.Actor = actor;
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<WorkItemService>());
    }

    private Task<WorkItemResult<VersionedWorkItem>> Create(Actor caller, CreateWorkItemRequest request) =>
        As(caller, s => s.CreateAsync(request, Ct));

    private Task<WorkItemResult<VersionedWorkItem>> Patch(Actor caller, Guid id, string patch, string? ifMatch) =>
        As(caller, s => s.UpdateAsync(id, JsonNode.Parse(patch)!.AsObject(), ifMatch, Ct));

    private static CreateWorkItemRequest Incident(Guid? requester = null, Guid? group = null, Guid? assignee = null, JsonObject? ext = null) =>
        new("incident", "  VPN is down  ", "Since 9am", null, requester, group, assignee, ext);

    private static Actor Manager => Actors.Person(Ids.Mia, BuiltInRoles.ServiceDeskManager);

    private static Actor NetworkAgent => Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

    private async Task<VersionedWorkItem> Seed(Guid? requester = null, Guid? group = null)
    {
        var manager = Manager;
        var result = await Create(manager, Incident(requester ?? Ids.Alice, group));
        Assert.Null(result.Error);
        return result.Value!;
    }

    /// <summary>Makes the fake schema service behave like a set-fields rule writing <paramref name="values"/>.</summary>
    private void RuleSets(string ruleKey, params (string Path, JsonNode? Value)[] values) =>
        _schemas.Rules = (record, _) =>
        {
            var applied = new List<RuleApplication>();
            foreach (var (path, value) in values)
            {
                var (parent, key) = path.StartsWith("ext.", StringComparison.Ordinal) ? (record["ext"]!.AsObject(), path[4..]) : (record, path);
                applied.Add(new RuleApplication(ruleKey, path, parent[key]?.DeepClone(), value?.DeepClone()));
                parent[key] = value?.DeepClone();
            }

            return applied;
        };

    [Fact]
    public async Task Rules_act_for_the_administrator_so_they_can_route_a_self_service_ticket()
    {
        RuleSets("route_vpn", ("priority", 2), ("assignmentGroupId", Ids.Network.ToString()), ("assigneeId", Ids.Bob.ToString()), ("ext.source", "portal"));

        var result = await Create(Actors.Person(Ids.Alice), Incident());

        Assert.Null(result.Error);
        var item = result.Value!.Item;
        Assert.Equal(2, item.Priority);
        Assert.Equal(Ids.Network, item.AssignmentGroup?.Id);
        Assert.Equal(Ids.Bob, item.Assignee?.Id);
        Assert.Equal("portal", item.Ext["source"]!.GetValue<string>());
    }

    public static TheoryData<string, string, string> InvalidRuleOutputs => new()
    {
        { "priority", "9", "priority" },
        { "priority", "\"high\"", "priority" },
        { "title", "\"\"", "title" },
        { "assigneeId", $"\"{Ids.Carol}\"", "assigneeId" },
        { "assignmentGroupId", "\"not-a-guid\"", "assignmentGroupId" },
        { "status", "\"closed\"", "status" },
    };

    [Theory]
    [MemberData(nameof(InvalidRuleOutputs))]
    public async Task Values_a_rule_produces_are_validated_like_caller_input(string path, string json, string errorField)
    {
        // Carol isn't in Network, so assigning her there is invalid even though a rule did it.
        RuleSets("bad_rule", ("assignmentGroupId", Ids.Network.ToString()), (path, JsonNode.Parse(json)));

        var result = await Create(Manager, Incident());

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
        var messages = result.Error!.Errors![errorField];
        Assert.All(messages, m => Assert.EndsWith("(set by rule 'bad_rule')", m, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rule_changes_on_update_are_saved_and_listed_in_the_event()
    {
        var seeded = await Seed();
        RuleSets("escalate", ("priority", 1));

        var result = await Patch(Manager, seeded.Item.Id, """{"title": "VPN down for everyone"}""", ETag(seeded));

        Assert.Null(result.Error);
        Assert.Equal(1, result.Value!.Item.Priority);
        var updated = (await Events()).Last(e => e.Type == WorkItemEvents.Updated).Payload;
        Assert.Equal(["priority", "title"], updated["changedFields"]!.AsArray().Select(f => f!.GetValue<string>()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Rules_do_not_run_when_the_caller_changes_nothing()
    {
        var seeded = await Seed();
        RuleSets("escalate", ("priority", 1));
        var validations = _schemas.Validations.Count;

        var result = await Patch(Manager, seeded.Item.Id, """{"title": "VPN is down"}""", ETag(seeded));

        Assert.Equal(3, result.Value!.Item.Priority);
        Assert.Equal(validations, _schemas.Validations.Count);
    }

    [Fact]
    public async Task Self_service_creates_for_themselves_with_defaults()
    {
        var result = await Create(Actors.Person(Ids.Alice), Incident());

        Assert.Null(result.Error);
        var item = result.Value!.Item;
        Assert.Equal("VPN is down", item.Title);
        Assert.Equal(new PersonRefDto(Ids.Alice, "Alice"), item.Requester);
        Assert.Equal(new PersonRefDto(Ids.Alice, "Alice"), item.CreatedBy);
        Assert.Equal(3, item.Priority);
        Assert.Equal("new", item.Status);
        Assert.Equal(StateCategory.New, item.StateCategory);
        Assert.Equal("incident", item.CoreTypeKey);
        Assert.Equal(Actors.Now, item.CreatedAt);
    }

    [Fact]
    public async Task Creating_for_someone_else_requires_create_on_behalf()
    {
        var denied = await Create(Actors.Person(Ids.Alice), Incident(requester: Ids.Bob));
        var allowed = await Create(Actors.Person(Ids.Carol, BuiltInRoles.Agent), Incident(requester: Ids.Bob));

        Assert.Equal(WorkItemErrorKind.Forbidden, denied.Error?.Kind);
        Assert.Equal(Ids.Bob, allowed.Value?.Item.Requester.Id);
        Assert.Equal(Ids.Carol, allowed.Value?.Item.CreatedBy.Id);
    }

    [Fact]
    public async Task Self_service_cannot_route_their_ticket()
    {
        var result = await Create(Actors.Person(Ids.Alice), Incident(group: Ids.Network));

        Assert.Equal(WorkItemErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task Caller_without_person_record_cannot_create()
    {
        var result = await Create(Actors.WithoutPerson(BuiltInRoles.ServiceDeskManager), Incident());

        Assert.Equal(WorkItemErrorKind.Forbidden, result.Error?.Kind);
    }

    [Theory]
    [InlineData(null, "typeKey")]
    [InlineData("nope", "typeKey")]
    [InlineData("work_item", "typeKey")]
    [InlineData("server", "typeKey")]
    public async Task Type_must_be_a_concrete_work_item_type(string? typeKey, string field)
    {
        var result = await Create(Actors.Person(Ids.Alice), Incident() with { TypeKey = typeKey });

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
        Assert.True(result.Error!.Errors.ContainsKey(field));
    }

    [Fact]
    public async Task Core_fields_are_validated_together()
    {
        var result = await Create(Actors.Person(Ids.Alice), new CreateWorkItemRequest("incident", " ", null, 9, null, null, null, null));

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
        Assert.Equal(["priority", "title"], result.Error!.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Derived_type_fields_are_validated_by_metadata()
    {
        var missing = await Create(Actors.Person(Ids.Alice), Incident() with { TypeKey = "security_incident" });
        var ok = await Create(Actors.Person(Ids.Alice), Incident(ext: new JsonObject { ["severity"] = "high" }) with { TypeKey = "security_incident" });

        Assert.Equal(["ext.severity"], missing.Error!.Errors.Keys);
        Assert.Equal("incident", ok.Value!.Item.CoreTypeKey);
        Assert.Equal("high", ok.Value.Item.Ext["severity"]!.GetValue<string>());

        var record = _schemas.Validations[^1].Record;
        Assert.Equal(Ids.Alice.ToString(), record["requesterId"]!.GetValue<string>());
        Assert.Equal("VPN is down", record["title"]!.GetValue<string>());
        Assert.Equal("new", record["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Items_outside_read_scope_are_not_found()
    {
        var seeded = await Seed(requester: Ids.Alice);

        var bob = await As(Actors.Person(Ids.Bob), s => s.GetAsync(seeded.Item.Id, Ct));
        var alice = await As(Actors.Person(Ids.Alice), s => s.GetAsync(seeded.Item.Id, Ct));

        Assert.Equal(WorkItemErrorKind.NotFound, bob.Error?.Kind);
        Assert.Null(alice.Error);
    }

    [Fact]
    public async Task List_is_filtered_by_scope_and_pages_newest_first()
    {
        var first = await Seed(requester: Ids.Alice);
        _time.Advance(TimeSpan.FromMinutes(1));
        await Seed(requester: Ids.Bob);
        _time.Advance(TimeSpan.FromMinutes(1));
        var third = await Seed(requester: Ids.Alice);

        var page1 = await As(Actors.Person(Ids.Alice), s => s.ListAsync(new WorkItemQuery(null, null, null, null, 1), Ct));
        var page2 = await As(Actors.Person(Ids.Alice), s => s.ListAsync(new WorkItemQuery(null, null, null, page1.Value!.NextBefore, 1), Ct));

        Assert.Equal([third.Item.Id], page1.Value!.Items.Select(i => i.Id));
        Assert.Equal([first.Item.Id], page2.Value!.Items.Select(i => i.Id));
        Assert.Null(page2.Value.NextBefore);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task List_limit_is_bounded(int limit)
    {
        var result = await As(Actors.Person(Ids.Alice), s => s.ListAsync(new WorkItemQuery(null, null, null, null, limit), Ct));

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task Update_requires_if_match()
    {
        var seeded = await Seed(group: Ids.Network);
        var agent = NetworkAgent;

        var missing = await Patch(agent, seeded.Item.Id, """{"priority":2}""", null);
        var stale = await Patch(agent, seeded.Item.Id, """{"priority":2}""", "\"999\"");
        var wildcard = await Patch(agent, seeded.Item.Id, """{"priority":2}""", "*");

        Assert.Equal(WorkItemErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(WorkItemErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Equal(WorkItemErrorKind.PreconditionFailed, wildcard.Error?.Kind);
    }

    [Fact]
    public async Task Agent_updates_a_group_item()
    {
        var seeded = await Seed(group: Ids.Network);
        _time.Advance(TimeSpan.FromMinutes(5));

        var result = await Patch(NetworkAgent, seeded.Item.Id,
            $$"""{"title":"VPN down for all","priority":1,"status":"in_progress","assigneeId":"{{Ids.Bob}}"}""", ETag(seeded));

        Assert.Null(result.Error);
        var item = result.Value!.Item;
        Assert.Equal("VPN down for all", item.Title);
        Assert.Equal(1, item.Priority);
        Assert.Equal(StateCategory.Active, item.StateCategory);
        Assert.Equal(new PersonRefDto(Ids.Bob, "Bob"), item.Assignee);
        Assert.Equal(new GroupRefDto(Ids.Network, "network", "Network"), item.AssignmentGroup);
        Assert.Equal(Actors.Now.AddMinutes(5), item.UpdatedAt);
        Assert.Equal("new", _schemas.Validations[^1].Previous!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Viewer_without_update_scope_is_forbidden_not_hidden()
    {
        var seeded = await Seed(requester: Ids.Alice);

        var auditor = await Patch(Actors.Person(Ids.Lee, BuiltInRoles.Auditor), seeded.Item.Id, """{"priority":1}""", ETag(seeded));
        var requester = await Patch(Actors.Person(Ids.Alice, BuiltInRoles.Agent), seeded.Item.Id, """{"priority":1}""", ETag(seeded));
        var stranger = await Patch(Actors.Person(Ids.Carol, BuiltInRoles.Agent, Ids.Database), seeded.Item.Id, """{"priority":1}""", ETag(seeded));

        Assert.Equal(WorkItemErrorKind.Forbidden, auditor.Error?.Kind);
        Assert.Equal(WorkItemErrorKind.Forbidden, requester.Error?.Kind);
        Assert.Equal(WorkItemErrorKind.NotFound, stranger.Error?.Kind);
    }

    [Fact]
    public async Task Agent_routes_to_another_team_unassigned()
    {
        var seeded = await Seed(group: Ids.Network);

        var result = await Patch(NetworkAgent, seeded.Item.Id, $$"""{"assignmentGroupId":"{{Ids.Hr}}"}""", ETag(seeded));

        Assert.Null(result.Error);
        Assert.Equal(Ids.Hr, result.Value!.Item.AssignmentGroup?.Id);
        Assert.Null(result.Value.Item.Assignee);
    }

    [Fact]
    public async Task Agent_cannot_pick_the_person_in_another_team()
    {
        var seeded = await Seed(group: Ids.Network);

        var result = await Patch(NetworkAgent, seeded.Item.Id, $$"""{"assignmentGroupId":"{{Ids.Hr}}","assigneeId":"{{Ids.Carol}}"}""", ETag(seeded));

        Assert.Equal(WorkItemErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task Invalid_transitions_and_statuses_are_rejected()
    {
        var seeded = await Seed(group: Ids.Network);
        var agent = NetworkAgent;
        var closed = await Patch(agent, seeded.Item.Id, """{"status":"closed","resolutionCode":"fixed"}""", ETag(seeded));

        var reopen = await Patch(agent, seeded.Item.Id, """{"status":"in_progress"}""", ETag(closed.Value!));
        var unknown = await Patch(agent, seeded.Item.Id, """{"status":"done"}""", ETag(closed.Value!));

        Assert.Equal(WorkItemErrorKind.Validation, reopen.Error?.Kind);
        Assert.Contains("final", reopen.Error!.Detail, StringComparison.Ordinal);
        Assert.Equal(WorkItemErrorKind.Validation, unknown.Error?.Kind);
    }

    private async Task<T> AsAutomation<T>(Func<IWorkItemAutomation, Task<T>> action)
    {
        _identity.Actor = Actor.Nobody;
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IWorkItemAutomation>());
    }

    private static readonly EventCause Cause = new("route_p1", 1);

    [Fact]
    public async Task Automation_updates_any_item_and_tags_its_events_with_the_cause()
    {
        var seeded = await Seed();

        var result = await AsAutomation(a => a.UpdateAsync(seeded.Item.Id, JsonNode.Parse($$"""{"priority": 1, "status": "in_progress", "assignmentGroupId": "{{Ids.Hr}}"}""")!.AsObject(), Cause, Ct));
        var snapshot = await AsAutomation(a => a.GetAsync(seeded.Item.Id, Ct));

        Assert.True(result.Succeeded);
        Assert.Equal((1, "in_progress", Ids.Hr.ToString()), (snapshot!.Record["priority"]!.GetValue<int>(), snapshot.Record["status"]!.GetValue<string>(), snapshot.Record["assignmentGroupId"]!.GetValue<string>()));
        Assert.Equal(seeded.Item.Number, snapshot.Record["number"]!.GetValue<string>());
        var events = await Events();
        Assert.All(events.Where(e => e.Type != WorkItemEvents.Created), e => Assert.Equal("route_p1", e.Payload["cause"]!["automationRule"]!.GetValue<string>()));
        Assert.Null(events.Single(e => e.Type == WorkItemEvents.Created).Payload["cause"]);
    }

    [Fact]
    public async Task Automation_changes_are_still_validated()
    {
        var seeded = await Seed();

        var badTransition = await AsAutomation(a => a.UpdateAsync(seeded.Item.Id, JsonNode.Parse("""{"status": "bogus"}""")!.AsObject(), Cause, Ct));
        var badAssignee = await AsAutomation(a => a.UpdateAsync(seeded.Item.Id, JsonNode.Parse($$"""{"assignmentGroupId": "{{Ids.Hr}}", "assigneeId": "{{Ids.Bob}}"}""")!.AsObject(), Cause, Ct));
        var missing = await AsAutomation(a => a.UpdateAsync(Guid.NewGuid(), JsonNode.Parse("""{"priority": 1}""")!.AsObject(), Cause, Ct));

        Assert.Contains(badTransition.Errors, e => e.StartsWith("status:", StringComparison.Ordinal));
        Assert.Contains(badAssignee.Errors, e => e.StartsWith("assigneeId:", StringComparison.Ordinal));
        Assert.False(missing.Succeeded);
    }

    [Fact]
    public async Task A_rejected_automation_change_is_not_saved_by_a_later_change_in_the_same_scope()
    {
        var seeded = (await Create(Manager, Incident(ext: JsonNode.Parse("""{"severity": "high"}""")!.AsObject()) with { TypeKey = "security_incident" })).Value!;
        _identity.Actor = Actor.Nobody;
        await using var scope = _services.CreateAsyncScope();
        var automation = scope.ServiceProvider.GetRequiredService<IWorkItemAutomation>();

        // The patch is applied to the entity before validation rejects it (severity is required).
        var rejected = await automation.UpdateAsync(seeded.Item.Id, JsonNode.Parse("""{"title": "Sneaky", "ext": {"severity": null}}""")!.AsObject(), Cause, Ct);
        var created = await automation.CreateAsync(new AutomationWorkItemRequest("incident", "Follow-up", Ids.Alice), Cause, Ct);

        Assert.False(rejected.Succeeded);
        Assert.True(created.Succeeded);
        Assert.Equal("VPN is down", (await AsAutomation(a => a.GetAsync(seeded.Item.Id, Ct)))!.Record["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task Automation_creates_items_for_an_active_requester_in_the_types_initial_status()
    {
        var created = await AsAutomation(a => a.CreateAsync(new AutomationWorkItemRequest("incident", "Check backups", Ids.Alice, Priority: 2), Cause, Ct));
        var inactive = await AsAutomation(a => a.CreateAsync(new AutomationWorkItemRequest("incident", "x", Ids.Gone), Cause, Ct));
        var abstractType = await AsAutomation(a => a.CreateAsync(new AutomationWorkItemRequest("work_item", "x", Ids.Alice), Cause, Ct));

        var snapshot = await AsAutomation(a => a.GetAsync(created.WorkItemId!.Value, Ct));
        Assert.Equal(("new", 2, Ids.Alice), (snapshot!.Record["status"]!.GetValue<string>(), snapshot.Record["priority"]!.GetValue<int>(), snapshot.RequesterId));
        Assert.Equal("route_p1", (await Events()).Single(e => e.Type == WorkItemEvents.Created).Payload["cause"]!["automationRule"]!.GetValue<string>());
        Assert.Contains(inactive.Errors, e => e.StartsWith("requesterId:", StringComparison.Ordinal));
        Assert.Contains(abstractType.Errors, e => e.StartsWith("typeKey:", StringComparison.Ordinal));
    }

    /// <summary>triage (New) → working (Active) → done (Closed); parked (Pending) is inactive.</summary>
    private static LifecycleInfo TriageLifecycle(string initial = "triage") => new(
        initial,
        [
            new("triage", "Triage", StateCategory.New, true),
            new("working", "Working", StateCategory.Active, true),
            new("parked", "Parked", StateCategory.Pending, false),
            new("done", "Done", StateCategory.Closed, true),
        ],
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["triage"] = ["working", "parked"],
            ["working"] = ["done", "parked"],
        });

    [Fact]
    public async Task New_items_start_in_their_types_initial_status()
    {
        _schemas.Lifecycles["incident"] = TriageLifecycle();

        var created = await Create(Manager, Incident());

        Assert.Equal("triage", created.Value!.Item.Status);
        Assert.Equal("Triage", created.Value.Item.StatusLabel);
        Assert.Equal(StateCategory.New, created.Value.Item.StateCategory);
    }

    [Fact]
    public async Task Status_changes_follow_the_types_lifecycle_and_take_its_category()
    {
        _schemas.Lifecycles["incident"] = TriageLifecycle();
        var seeded = await Seed(group: Ids.Network);

        var skip = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"done"}""", ETag(seeded));
        var working = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"working"}""", ETag(seeded));
        var done = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"done","resolutionCode":"fixed"}""", ETag(working.Value!));

        Assert.Equal(WorkItemErrorKind.Validation, skip.Error?.Kind);
        Assert.Contains("Allowed: working", skip.Error!.Detail, StringComparison.Ordinal);
        Assert.Equal(StateCategory.Active, working.Value!.Item.StateCategory);
        Assert.Equal(StateCategory.Closed, done.Value!.Item.StateCategory);
        Assert.Equal("Done", done.Value.Item.StatusLabel);
        Assert.NotNull(done.Value.Item.ClosedAt);
    }

    [Fact]
    public async Task Inactive_statuses_cannot_be_entered_or_offered()
    {
        _schemas.Lifecycles["incident"] = TriageLifecycle();
        var seeded = await Seed(group: Ids.Network);
        var working = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"working"}""", ETag(seeded));

        var parked = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"parked"}""", ETag(working.Value!));
        var back = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"triage"}""", ETag(working.Value!));

        Assert.Contains("no longer in use", parked.Error!.Detail, StringComparison.Ordinal);
        Assert.Contains("Allowed: done.", back.Error!.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Items_in_a_status_their_lifecycle_dropped_can_move_to_any_active_status()
    {
        var seeded = await Seed(group: Ids.Network);
        _schemas.Lifecycles["incident"] = TriageLifecycle();

        var listed = await As(Manager, s => s.GetAsync(seeded.Item.Id, Ct));
        var repaired = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"done","resolutionCode":"fixed"}""", ETag(seeded));

        Assert.Equal("new", listed.Value!.Item.StatusLabel);
        Assert.Null(repaired.Error);
        Assert.Equal(StateCategory.Closed, repaired.Value!.Item.StateCategory);
    }

    [Fact]
    public async Task Types_without_a_usable_lifecycle_fail_closed()
    {
        var seeded = await Seed(group: Ids.Network);
        _schemas.Lifecycles["incident"] = null;

        var created = await Create(Manager, Incident());
        var moved = await Patch(NetworkAgent, seeded.Item.Id, """{"status":"in_progress"}""", ETag(seeded));

        Assert.Equal(WorkItemErrorKind.Validation, created.Error?.Kind);
        Assert.Equal(WorkItemErrorKind.Validation, moved.Error?.Kind);
    }

    [Fact]
    public async Task An_inactive_initial_status_blocks_creation()
    {
        _schemas.Lifecycles["incident"] = TriageLifecycle(initial: "parked");

        var created = await Create(Manager, Incident());

        Assert.Contains("no usable lifecycle", created.Error!.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"requesterId":"00000000-0000-0000-0000-00000000a11c"}""", "requesterId")]
    [InlineData("""{"assigneeId":"bob"}""", "assigneeId")]
    [InlineData("""{"assignmentGroupId":42}""", "assignmentGroupId")]
    [InlineData("""{"typeKey":"problem"}""", "typeKey")]
    [InlineData("""{"isAdmin":true}""", "isAdmin")]
    [InlineData("""{"title":null}""", "title")]
    [InlineData("""{"title":42}""", "title")]
    [InlineData("""{"priority":"high"}""", "priority")]
    [InlineData("""{"priority":0}""", "priority")]
    [InlineData("""{"ext":[1]}""", "ext")]
    public async Task Patch_rejects_read_only_unknown_and_malformed_fields(string patch, string field)
    {
        var seeded = await Seed(group: Ids.Network);

        var result = await Patch(Manager, seeded.Item.Id, patch, ETag(seeded));

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
        Assert.True(result.Error!.Errors.ContainsKey(field), string.Join(",", result.Error.Errors.Keys));
    }

    [Fact]
    public async Task Ext_is_merge_patched()
    {
        var manager = Manager;
        var created = await Create(manager, Incident(ext: new JsonObject { ["severity"] = "high", ["vector"] = "email" }) with { TypeKey = "security_incident" });

        var patched = await Patch(manager, created.Value!.Item.Id, """{"ext":{"vector":null,"host":"web01"}}""", ETag(created.Value));

        Assert.Null(patched.Error);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"severity":"high","host":"web01"}"""), patched.Value!.Item.Ext));
    }

    [Fact]
    public async Task Metadata_errors_block_the_update()
    {
        var manager = Manager;
        var created = await Create(manager, Incident(ext: new JsonObject { ["severity"] = "high" }) with { TypeKey = "security_incident" });

        var result = await Patch(manager, created.Value!.Item.Id, """{"ext":{"severity":null}}""", ETag(created.Value));
        var reread = await As(manager, s => s.GetAsync(created.Value.Item.Id, Ct));

        Assert.Equal(["ext.severity"], result.Error!.Errors.Keys);
        Assert.Equal("high", reread.Value!.Item.Ext["severity"]!.GetValue<string>());
    }

    [Fact]
    public async Task Empty_patch_changes_nothing()
    {
        var seeded = await Seed(group: Ids.Network);
        _time.Advance(TimeSpan.FromHours(1));

        var result = await Patch(Manager, seeded.Item.Id, """{"title":"VPN is down"}""", ETag(seeded));

        Assert.Equal(Actors.Now, result.Value!.Item.UpdatedAt);
    }

    [Fact]
    public async Task Assignee_must_be_an_active_person_in_the_assignment_group()
    {
        var notMember = await Create(Manager, Incident(group: Ids.Network, assignee: Ids.Carol));
        var noGroup = await Create(Manager, Incident(assignee: Ids.Bob));
        var service = await Create(Manager, Incident(group: Ids.Network, assignee: Ids.Bot));
        var inactive = await Create(Manager, Incident(group: Ids.Hr, assignee: Ids.Gone));
        var unknownGroup = await Create(Manager, Incident(group: Guid.NewGuid()));
        var ok = await Create(Manager, Incident(group: Ids.Network, assignee: Ids.Bob));

        Assert.Equal(["assigneeId"], notMember.Error!.Errors.Keys);
        Assert.Equal(["assigneeId"], noGroup.Error!.Errors.Keys);
        Assert.Equal(["assigneeId"], service.Error!.Errors.Keys);
        Assert.Equal(["assigneeId"], inactive.Error!.Errors.Keys);
        Assert.Equal(["assignmentGroupId"], unknownGroup.Error!.Errors.Keys);
        Assert.Null(ok.Error);
    }

    [Fact]
    public async Task Moving_to_another_group_requires_a_member_assignee()
    {
        var created = await Create(Manager, Incident(group: Ids.Network, assignee: Ids.Bob));

        var keepsBob = await Patch(Manager, created.Value!.Item.Id, $$"""{"assignmentGroupId":"{{Ids.Database}}"}""", ETag(created.Value));
        var clearsBob = await Patch(Manager, created.Value.Item.Id, $$"""{"assignmentGroupId":"{{Ids.Database}}","assigneeId":null}""", ETag(created.Value));

        Assert.Equal(["assigneeId"], keepsBob.Error!.Errors.Keys);
        Assert.Null(clearsBob.Error);
        Assert.Null(clearsBob.Value!.Item.Assignee);
    }

    [Fact]
    public async Task Requester_on_behalf_must_be_an_active_person()
    {
        var unknown = await Create(Manager, Incident(requester: Guid.NewGuid()));
        var inactive = await Create(Manager, Incident(requester: Ids.Gone));

        Assert.Equal(["requesterId"], unknown.Error!.Errors.Keys);
        Assert.Equal(["requesterId"], inactive.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Agent_creates_and_takes_an_item_in_their_group()
    {
        var result = await Create(NetworkAgent, Incident(group: Ids.Network, assignee: Ids.Bob));

        Assert.Null(result.Error);
        Assert.Equal(Ids.Bob, result.Value!.Item.Assignee?.Id);
    }

    private async Task<List<(string Type, JsonObject Payload)>> Events()
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        return [.. (await db.OutboxMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(Ct)).Select(m => (m.Type, JsonNode.Parse(m.Payload)!.AsObject()))];
    }

    [Fact]
    public async Task Changes_are_published_as_outbox_events()
    {
        var created = await Create(Manager, Incident(group: Ids.Network));
        await Patch(Manager, created.Value!.Item.Id, """{"priority":1,"status":"in_progress"}""", ETag(created.Value));

        // Ids generated within one frozen millisecond don't sort reliably, so look events up by type.
        var events = (await Events()).ToDictionary(e => e.Type, e => e.Payload);

        Assert.Equal(["workitem.created", "workitem.state_changed", "workitem.updated"], events.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(created.Value.Item.Id.ToString(), events["workitem.created"]["id"]!.GetValue<string>());
        Assert.Equal(["priority", "stateCategory", "status"],
            events["workitem.updated"]["changedFields"]!.AsArray().Select(f => f!.GetValue<string>()).Order(StringComparer.Ordinal));
        var stateChanged = events["workitem.state_changed"];
        Assert.Equal(("new", "in_progress"), (stateChanged["fromStatus"]!.GetValue<string>(), stateChanged["toStatus"]!.GetValue<string>()));
        Assert.All(events.Values, payload => Assert.DoesNotContain("VPN", payload.ToJsonString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rejected_or_empty_changes_publish_nothing()
    {
        var created = await Create(Manager, Incident(group: Ids.Network));

        await Patch(Manager, created.Value!.Item.Id, """{"title":"VPN is down"}""", ETag(created.Value));
        await Patch(Manager, created.Value.Item.Id, """{"status":"bogus"}""", ETag(created.Value));
        await Create(Actors.Person(Ids.Alice), Incident() with { TypeKey = "security_incident" });

        Assert.Equal(["workitem.created"], (await Events()).Select(e => e.Type));
    }

    private Task<WorkItemResult<WorkItemPage>> List(Actor actor, string filter) =>
        As(actor, s => s.ListAsync(new WorkItemQuery(null, null, null, null, null, filter), Ct));

    [Fact]
    public async Task Filter_narrows_the_list()
    {
        var urgent = await Create(Manager, Incident(group: Ids.Network) with { Priority = 1 });
        await Create(Manager, Incident(group: Ids.Network) with { Priority = 4 });

        var result = await List(Manager, $$"""{"and":[{"<=":[{"var":"priority"},2]},{"==":[{"var":"assignmentGroupId"},"{{Ids.Network}}"]}]}""");

        Assert.Equal([urgent.Value!.Item.Id], result.Value!.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Exports_over_the_limit_are_refused_rather_than_cut_short()
    {
        await Seed();
        await Seed();
        Task<WorkItemResult<IReadOnlyList<WorkItemDto>>> Export() => As(Manager, s => s.ExportAsync(new WorkItemQuery(null, null, null, null, null), Ct));

        _settings.Values[ServiceDeskSettings.MaxExportRows] = 1;
        var refused = await Export();
        _settings.Values[ServiceDeskSettings.MaxExportRows] = 2;
        var allowed = await Export();

        Assert.Null(refused.Value);
        Assert.NotNull(refused.Error);
        Assert.Equal(2, allowed.Value!.Count);
    }

    [Fact]
    public async Task Filter_cannot_widen_row_level_security()
    {
        await Seed(requester: Ids.Bob);
        var alices = await Seed(requester: Ids.Alice);

        var everything = await List(Actors.Person(Ids.Alice), """{"or":[true,{"==":[{"var":"requesterId"},"00000000-0000-0000-0000-000000000b0b"]}]}""");

        Assert.Equal([alices.Item.Id], everything.Value!.Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"==":[{"var":"version"},1]}""")]
    [InlineData("""{"==":[{"var":"priority"},"high"]}""")]
    [InlineData("""{"cat":["a","b"]}""")]
    [InlineData("""{"==":[{"var":"requesterId"},"not-a-guid"]}""")]
    public async Task Invalid_filters_are_rejected(string filter)
    {
        var result = await List(Manager, filter);

        Assert.Equal(WorkItemErrorKind.Validation, result.Error?.Kind);
        Assert.True(result.Error!.Errors.ContainsKey("filter"));
    }

    [Theory]
    [InlineData("""{"contains":[{"var":"ext.site"},"x"]}""")]
    [InlineData("""{"contains":[{"var":"description"},"x"]}""")]
    [InlineData("""{"contains":[{"var":"title"},"x"]}""")]
    [InlineData("""{"==":[{"var":"number"},1]}""")]
    public void Schedules_cannot_filter_on_what_tickets_say(string filter)
    {
        Assert.True(WorkItemFilter.TryParse(filter, DateTimeOffset.UnixEpoch, out _, out _));
        Assert.False(WorkItemFilter.TryParse(filter, DateTimeOffset.UnixEpoch, WorkItemFilter.OperationalFields, out _, out var error));
        Assert.Contains("not queryable", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overlong_filter_is_rejected() =>
        Assert.Equal(WorkItemErrorKind.Validation, (await List(Manager, new string(' ', WorkItemFilter.MaxLength) + "true")).Error?.Kind);
}
