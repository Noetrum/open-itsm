using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using static Noetrum.Modules.Metadata.Tests.Definitions;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class RuleEngineTests
{
    private static readonly JsonLogicEvaluator Evaluator = JsonLogicEvaluator.CreateDefault();

    private static readonly RuleEngine Engine = new(
        Evaluator,
        new RecordValidator(Evaluator, NullLogger<RecordValidator>.Instance),
        NullLogger<RuleEngine>.Instance);

    private static readonly FieldDefinition[] Fields =
    [
        Field(CoreTypes.Incident, "impact", FieldType.Choice, f => f.Options = ["low", "high"]),
        Field(CoreTypes.Incident, "urgency", FieldType.Choice, f => f.Options = ["low", "high"]),
        Field(CoreTypes.Incident, "category", FieldType.Choice, f => f.Options = ["hardware", "software", "network"]),
        Field(CoreTypes.Incident, "subcategory", FieldType.Choice, f => f.Options = ["laptop", "printer", "vpn", "wifi", "office"]),
        Field(CoreTypes.Incident, "score", FieldType.WholeNumber),
        Field(CoreTypes.Incident, "source", FieldType.Text),
        Field(CoreTypes.Incident, "vendor_ticket", FieldType.Text),
        Field(CoreTypes.Incident, "notes", FieldType.Text),
    ];

    private static ResolvedType Incident(params RuleDefinition[] rules)
    {
        var hierarchy = new TypeHierarchy([], Fields, rules);
        hierarchy.TryResolve(CoreTypes.Incident, out var type);
        return type;
    }

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonNode? Expr(string json) => JsonNode.Parse(json);

    private static RuleDefinition Default(string key, string field, string value, string? condition = null) =>
        Rule(CoreTypes.Incident, key, RuleKind.Default, field, condition, r => r.Value = Expr(value));

    private static RuleDefinition Calculated(string key, string field, string value, string? condition = null, int priority = 0) =>
        Rule(CoreTypes.Incident, key, RuleKind.Calculated, field, condition, r => { r.Value = Expr(value); r.Priority = priority; });

    private static RuleDefinition SetFields(string key, string assignments, string? condition = null, int priority = 0) =>
        Rule(CoreTypes.Incident, key, RuleKind.SetFields, null, condition, r => { r.Assignments = Json(assignments); r.Priority = priority; });

    private static RuleDefinition ReadOnly(string key, string field, string? condition = null) =>
        Rule(CoreTypes.Incident, key, RuleKind.ReadOnly, field, condition);

    private static RuleDefinition Allowed(string key, string field, string[] options, string? condition = null, int priority = 0) =>
        Rule(CoreTypes.Incident, key, RuleKind.AllowedOptions, field, condition, r => { r.AllowedOptions = [.. options]; r.Priority = priority; });

    [Fact]
    public void Defaults_fill_empty_fields_on_create_only()
    {
        var type = Incident(
            Default("default_source", "source", "\"portal\""),
            Default("default_impact", "impact", "\"high\"", """{"==": [{"var": "priority"}, 1]}"""),
            Default("default_notes", "notes", "\"n/a\""));

        var created = Engine.Prepare(type, Json("""{"priority": 1, "ext": {"notes": "mine"}}"""), previous: null);

        Assert.True(created.IsValid);
        Assert.Equal("portal", created.Record["ext"]!["source"]!.GetValue<string>());
        Assert.Equal("high", created.Record["ext"]!["impact"]!.GetValue<string>());
        Assert.Equal("mine", created.Record["ext"]!["notes"]!.GetValue<string>());
        // Equal priorities run in rule-key order.
        Assert.Equal(["default_impact", "default_source"], created.AppliedRules.Select(a => a.RuleKey));

        var updated = Engine.Prepare(type, Json("""{"priority": 1, "ext": {}}"""), previous: Json("""{"priority": 2, "ext": {}}"""));
        Assert.Empty(updated.AppliedRules);
    }

    [Fact]
    public void Default_condition_false_leaves_the_field_empty()
    {
        var type = Incident(Default("default_impact", "impact", "\"high\"", """{"==": [{"var": "priority"}, 1]}"""));

        var prepared = Engine.Prepare(type, Json("""{"priority": 3, "ext": {}}"""), previous: null);

        Assert.Null(prepared.Record["ext"]!["impact"]);
    }

    [Fact]
    public void Calculated_value_replaces_what_the_caller_sent()
    {
        var type = Incident(Calculated("score", "score", """{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"impact": "high", "score": 99}}"""), previous: null);

        Assert.True(prepared.IsValid);
        Assert.Equal(10, prepared.Record["ext"]!["score"]!.GetValue<int>());
        var applied = Assert.Single(prepared.AppliedRules);
        Assert.Equal(("score", "ext.score", 99, 10), (applied.RuleKey, applied.Path, applied.Previous!.GetValue<int>(), applied.Value!.GetValue<int>()));
    }

    [Fact]
    public void Set_fields_rules_see_calculated_values()
    {
        var type = Incident(
            Calculated("score", "score", """{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}"""),
            SetFields("major", """{"priority": 1, "ext.urgency": "high"}""", """{">=": [{"var": "ext.score"}, 10]}"""));

        var prepared = Engine.Prepare(type, Json("""{"priority": 4, "ext": {"impact": "high"}}"""), previous: null);

        Assert.True(prepared.IsValid);
        Assert.Equal(1, prepared.Record["priority"]!.GetValue<int>());
        Assert.Equal("high", prepared.Record["ext"]!["urgency"]!.GetValue<string>());
        Assert.Equal(["score", "major", "major"], prepared.AppliedRules.Select(a => a.RuleKey));
    }

    [Fact]
    public void A_stored_rule_naming_who_a_request_is_for_is_ignored()
    {
        var rule = Rule(CoreTypes.ServiceRequest, "let_me_in", RuleKind.SetFields, null, null,
            r => r.Assignments = Json("""{"requestedForId": "8a3e3c62-0e0b-4d39-9d6b-6c7f4a0e1f00", "priority": 2}"""));
        new TypeHierarchy([], Fields, [rule]).TryResolve(CoreTypes.ServiceRequest, out var type);

        var prepared = Engine.Prepare(type, Json("""{"priority": 4, "ext": {}}"""), previous: null);

        Assert.True(prepared.IsValid);
        Assert.Null(prepared.Record["requestedForId"]);
        Assert.Equal(2, prepared.Record["priority"]!.GetValue<int>());
    }

    [Fact]
    public void Calculations_rerun_on_set_fields_output_but_set_fields_rules_do_not_rerun()
    {
        var type = Incident(
            Calculated("score", "score", """{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}"""),
            SetFields("major", """{"priority": 1}""", """{">=": [{"var": "ext.score"}, 10]}"""),
            SetFields("escalate_impact", """{"ext.impact": "high"}""", """{"==": [{"var": "ext.vendor_ticket"}, "VT-1"]}""", priority: -1));

        var prepared = Engine.Prepare(type, Json("""{"priority": 4, "ext": {"impact": "low", "vendor_ticket": "VT-1"}}"""), previous: null);

        // escalate_impact runs first (priority -1); "major" still sees the first-pass score (1), so it
        // doesn't fire; the final pass recomputes the score from the escalated impact.
        Assert.True(prepared.IsValid);
        Assert.Equal(4, prepared.Record["priority"]!.GetValue<int>());
        Assert.Equal(10, prepared.Record["ext"]!["score"]!.GetValue<int>());
        Assert.Equal(["score", "escalate_impact", "score"], prepared.AppliedRules.Select(a => a.RuleKey));
    }

    [Fact]
    public void Each_rule_runs_once_so_rules_that_feed_each_other_cannot_loop()
    {
        var type = Incident(
            SetFields("a", """{"ext.notes": {"cat": [{"var": "ext.notes"}, "a"]}}""", priority: 1),
            SetFields("b", """{"ext.notes": {"cat": [{"var": "ext.notes"}, "b"]}}""", priority: 2));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"notes": "x"}}"""), previous: null);

        Assert.Equal("xab", prepared.Record["ext"]!["notes"]!.GetValue<string>());
    }

    [Fact]
    public void Assignments_within_a_rule_all_see_the_record_before_that_rule()
    {
        var type = Incident(SetFields("swap", """{"ext.impact": {"var": "ext.urgency"}, "ext.urgency": {"var": "ext.impact"}}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"impact": "low", "urgency": "high"}}"""), previous: null);

        Assert.Equal("high", prepared.Record["ext"]!["impact"]!.GetValue<string>());
        Assert.Equal("low", prepared.Record["ext"]!["urgency"]!.GetValue<string>());
    }

    [Fact]
    public void Setting_null_clears_an_extension_field()
    {
        var type = Incident(SetFields("clear", """{"ext.vendor_ticket": null}""", """{"==": [{"var": "ext.source"}, "email"]}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"source": "email", "vendor_ticket": "VT-1"}}"""), previous: null);

        Assert.False(prepared.Record["ext"]!.AsObject().ContainsKey("vendor_ticket"));
        Assert.Equal("ext.vendor_ticket", Assert.Single(prepared.AppliedRules).Path);
    }

    [Fact]
    public void Read_only_fields_cannot_be_changed_but_can_be_resent_unchanged()
    {
        var type = Incident(ReadOnly("lock_ticket", "vendor_ticket", """{"!!": {"var": "ext.vendor_ticket"}}"""));
        var previous = Json("""{"ext": {"vendor_ticket": "VT-1"}}""");

        var changed = Engine.Prepare(type, Json("""{"ext": {"vendor_ticket": "VT-2"}}"""), previous);
        var cleared = Engine.Prepare(type, Json("""{"ext": {}}"""), previous);
        var unchanged = Engine.Prepare(type, Json("""{"ext": {"vendor_ticket": "VT-1", "notes": "hi"}}"""), previous);

        Assert.Equal(("ext.vendor_ticket", "read_only"), (Assert.Single(changed.Errors).Path, changed.Errors[0].Code));
        Assert.Equal("read_only", Assert.Single(cleared.Errors).Code);
        Assert.True(unchanged.IsValid);
    }

    [Fact]
    public void Read_only_is_judged_on_the_state_the_caller_loaded()
    {
        // The field only becomes read-only once set, so setting it the first time is allowed.
        var type = Incident(ReadOnly("lock_ticket", "vendor_ticket", """{"!!": {"var": "ext.vendor_ticket"}}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"vendor_ticket": "VT-1"}}"""), previous: Json("""{"ext": {}}"""));

        Assert.True(prepared.IsValid);
    }

    [Fact]
    public void Always_read_only_field_rejects_caller_values_on_create_but_takes_defaults()
    {
        var type = Incident(ReadOnly("lock_source", "source"), Default("default_source", "source", "\"agent\""));

        var rejected = Engine.Prepare(type, Json("""{"ext": {"source": "phone"}}"""), previous: null);
        var defaulted = Engine.Prepare(type, Json("""{"ext": {}}"""), previous: null);

        Assert.Equal("read_only", Assert.Single(rejected.Errors).Code);
        Assert.True(defaulted.IsValid);
        Assert.Equal("agent", defaulted.Record["ext"]!["source"]!.GetValue<string>());
    }

    [Fact]
    public void Allowed_options_depend_on_another_field_and_the_first_matching_rule_wins()
    {
        var type = Incident(
            Allowed("hardware_subs", "subcategory", ["laptop", "printer"], """{"==": [{"var": "ext.category"}, "hardware"]}""", priority: 1),
            Allowed("network_subs", "subcategory", ["vpn", "wifi"], """{"==": [{"var": "ext.category"}, "network"]}""", priority: 2),
            Allowed("fallback_subs", "subcategory", ["office"], priority: 3));

        Assert.True(Engine.Prepare(type, Json("""{"ext": {"category": "network", "subcategory": "vpn"}}"""), null).IsValid);

        var wrong = Engine.Prepare(type, Json("""{"ext": {"category": "hardware", "subcategory": "vpn"}}"""), null);
        Assert.Equal(("ext.subcategory", "option_not_allowed"), (Assert.Single(wrong.Errors).Path, wrong.Errors[0].Code));

        var form = Engine.EvaluateForm(type, Json("""{"ext": {"category": "software"}}"""), null);
        Assert.Equal(["office"], form.AllowedOptions["subcategory"]);
    }

    [Fact]
    public void Errors_on_values_a_rule_produced_name_the_rule()
    {
        var type = Incident(SetFields("bad_impact", """{"ext.impact": "catastrophic"}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {}}"""), previous: null);

        var error = Assert.Single(prepared.Errors);
        Assert.Equal(("ext.impact", "invalid_type", "bad_impact"), (error.Path, error.Code, error.RuleKey));
        Assert.EndsWith("(set by rule 'bad_impact')", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_that_cannot_be_evaluated_fail_closed()
    {
        // Unknown operators are rejected when rules are saved; this simulates one slipping through.
        const string broken = """{"no_such_op": [1]}""";
        var type = Incident(
            Calculated("broken_calc", "score", broken),
            SetFields("broken_condition", """{"priority": 1}""", broken),
            ReadOnly("broken_lock", "notes", broken),
            Allowed("broken_options", "impact", ["low"], broken));

        var prepared = Engine.Prepare(type, Json("""{"priority": 3, "ext": {"notes": "x", "impact": "low"}}"""), previous: null);

        Assert.False(prepared.IsValid);
        Assert.Contains(prepared.Errors, e => e is { Code: "rule_error", RuleKey: "broken_calc", Path: "ext.score" });
        Assert.Contains(prepared.Errors, e => e is { Code: "rule_error", RuleKey: "broken_condition" });
        Assert.Contains(prepared.Errors, e => e is { Code: "read_only", Path: "ext.notes" });
        Assert.Contains(prepared.Errors, e => e is { Code: "option_not_allowed", Path: "ext.impact" });
        Assert.Equal(3, prepared.Record["priority"]!.GetValue<int>());
    }

    [Fact]
    public void Form_state_reports_required_read_only_hidden_and_options()
    {
        var type = Incident(
            Calculated("score", "score", "1"),
            ReadOnly("lock_ticket", "vendor_ticket", """{"!!": {"var": "ext.vendor_ticket"}}"""),
            Rule(CoreTypes.Incident, "show_ticket", RuleKind.Visible, "vendor_ticket", """{"==": [{"var": "ext.source"}, "vendor"]}"""),
            Rule(CoreTypes.Incident, "show_notes_broken", RuleKind.Visible, "notes", """{"no_such_op": []}"""));

        var form = Engine.EvaluateForm(type, Json("""{"ext": {"source": "phone", "vendor_ticket": "VT-1"}}"""), null);

        Assert.Equal(new SortedSet<string>(["score", "vendor_ticket"]), new SortedSet<string>(form.ReadOnly));
        Assert.Equal(["vendor_ticket"], form.Hidden);
        Assert.Empty(form.Required);
    }

    [Fact]
    public void Visibility_is_a_hint_only_and_does_not_affect_saving()
    {
        var type = Incident(Rule(CoreTypes.Incident, "show_ticket", RuleKind.Visible, "vendor_ticket", """{"==": [1, 2]}"""));

        var prepared = Engine.Prepare(type, Json("""{"ext": {"vendor_ticket": "VT-1"}}"""), null);

        Assert.True(prepared.IsValid);
        Assert.Equal("VT-1", prepared.Record["ext"]!["vendor_ticket"]!.GetValue<string>());
    }

    [Fact]
    public void Input_record_is_not_modified()
    {
        var type = Incident(SetFields("p1", """{"priority": 1}"""));
        var input = Json("""{"priority": 3, "ext": {}}""");

        Engine.Prepare(type, input, previous: null);

        Assert.Equal(3, input["priority"]!.GetValue<int>());
    }

    [Fact]
    public void Disabled_override_switches_an_inherited_rule_off()
    {
        var hierarchy = new TypeHierarchy(
            [Type("security_incident", CoreTypes.Incident)],
            Fields,
            [
                SetFields("p1", """{"priority": 1}"""),
                Rule("security_incident", "p1", RuleKind.SetFields, configure: r => r.IsDisabled = true),
            ]);
        hierarchy.TryResolve("security_incident", out var type);

        Assert.Empty(Engine.Prepare(type, Json("""{"priority": 3, "ext": {}}"""), null).AppliedRules);
    }
}
