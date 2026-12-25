using System.Text.Json.Nodes;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Tests;

public sealed class AutomationEngineTests
{
    private static readonly AutomationEngine Engine = new(JsonLogicEvaluator.CreateDefault());

    private static readonly AutomationEvent Updated = new("workitem.updated", Guid.NewGuid(), ["priority"], null, null, null);

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Context(string record = """{"title": "VPN down", "priority": 1, "ext": {"site": "hq"}}""") =>
        AutomationEngine.Context(Json(record), Updated);

    [Fact]
    public void Conditions_see_the_record_and_the_event()
    {
        Assert.True(Engine.Matches(Json("""{"and": [{"==": [{"var": "priority"}, 1]}, {"in": ["priority", {"var": "event.changedFields"}]}]}"""), Context()));
        Assert.False(Engine.Matches(Json("""{"==": [{"var": "event.type"}, "workitem.created"]}"""), Context()));
        Assert.True(Engine.Matches(null, Context()));
    }

    [Fact]
    public void Set_fields_evaluates_expressions_into_a_merge_patch()
    {
        var planned = Engine.Plan(
            new AutomationActionDto(ActionKind.SetFields, Assignments: Json("""{"title": {"cat": ["[P1] ", {"var": "title"}]}, "ext.site": "dc1", "priority": 2}""")),
            Context(),
            Guid.Empty);

        Assert.True(JsonNode.DeepEquals(Json("""{"title": "[P1] VPN down", "ext": {"site": "dc1"}, "priority": 2}"""), planned.Patch));
    }

    [Fact]
    public void Assign_and_set_status_produce_patches()
    {
        var group = Guid.NewGuid();

        var assign = Engine.Plan(new AutomationActionDto(ActionKind.Assign, AssignmentGroupId: group), Context(), Guid.Empty);
        var status = Engine.Plan(new AutomationActionDto(ActionKind.SetStatus, Status: "in_progress"), Context(), Guid.Empty);

        Assert.True(JsonNode.DeepEquals(new JsonObject { ["assignmentGroupId"] = group.ToString(), ["assigneeId"] = null }, assign.Patch));
        Assert.Equal("in_progress", status.Patch!["status"]!.GetValue<string>());
    }

    [Fact]
    public void Create_work_item_evaluates_title_description_and_ext_for_the_same_requester()
    {
        var requester = Guid.NewGuid();

        var planned = Engine.Plan(
            new AutomationActionDto(ActionKind.CreateWorkItem, TypeKey: "task", Title: Json("""{"cat": ["Follow up: ", {"var": "title"}]}"""),
                Description: JsonValue.Create("Check the tunnel"), Priority: 2, Ext: Json("""{"site": {"var": "ext.site"}}""")),
            Context(),
            requester);

        var create = planned.Create!;
        Assert.Equal(("task", "Follow up: VPN down", "Check the tunnel", 2, requester), (create.TypeKey, create.Title, create.Description, create.Priority, create.RequesterId));
        Assert.Equal("hq", create.Ext!["site"]!.GetValue<string>());
        Assert.Equal("Follow up: VPN down", AutomationEngine.Describe(planned)["title"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"var": "nothing"}""")]
    [InlineData("42")]
    [InlineData("\"  \"")]
    public void Create_work_item_needs_a_text_title(string title)
    {
        var action = new AutomationActionDto(ActionKind.CreateWorkItem, TypeKey: "task", Title: JsonNode.Parse(title));

        Assert.Throws<ActionPlanException>(() => Engine.Plan(action, Context(), Guid.Empty));
    }

    [Fact]
    public void Failing_expressions_become_plan_errors()
    {
        var action = new AutomationActionDto(ActionKind.SetFields, Assignments: Json("""{"title": {"bogus_op": []}}"""));

        var error = Assert.Throws<ActionPlanException>(() => Engine.Plan(action, Context(), Guid.Empty));
        Assert.Contains("'title'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Actions_round_trip_through_storage()
    {
        IReadOnlyList<AutomationActionDto> actions =
        [
            new(ActionKind.SetStatus, Status: "resolved"),
            new(ActionKind.SetFields, Assignments: Json("""{"priority": 1}""")),
        ];

        var stored = AutomationEngine.WriteActions(actions);
        var read = AutomationEngine.ReadActions(stored);

        Assert.Equal("SetStatus", stored[0]!["kind"]!.GetValue<string>());
        Assert.Null(stored[0]!["assignments"]);
        Assert.Equal("resolved", read[0].Status);
        Assert.Equal(1, read[1].Assignments!["priority"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("""{"id": "0190f0a0-0000-7000-8000-000000000001", "typeKey": "incident", "changedFields": ["title"], "cause": {"automationRule": "r1", "depth": 2}}""", true)]
    [InlineData("""{"id": "0190f0a0-0000-7000-8000-000000000001", "fromStatus": "new", "toStatus": "closed", "stateCategory": "Closed"}""", true)]
    [InlineData("""{"id": "not-a-guid"}""", false)]
    [InlineData("""{"typeKey": "incident"}""", false)]
    [InlineData("""[1, 2]""", false)]
    [InlineData("""not json""", false)]
    public void Events_are_parsed_from_outbox_payloads(string payload, bool valid)
    {
        var message = new OutboxMessage(Guid.NewGuid(), "workitem.updated", payload, DateTimeOffset.UnixEpoch);

        Assert.Equal(valid, AutomationEvent.TryParse(message, out var parsed));
        if (valid && payload.Contains("cause", StringComparison.Ordinal))
        {
            Assert.Equal(new EventCause("r1", 2), parsed.Cause);
            Assert.Equal(["title"], parsed.ChangedFields);
        }
    }
}
