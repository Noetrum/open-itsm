using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;
using static Noetrum.Modules.Metadata.Tests.Definitions;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class RecordValidatorTests
{
    private static readonly RecordValidator Validator = new(JsonLogicEvaluator.CreateDefault(), NullLogger<RecordValidator>.Instance);

    private static readonly TypeHierarchy Hierarchy = new(
        [Type("security_incident", CoreTypes.Incident)],
        [
            Field(CoreTypes.Incident, "severity", FieldType.Choice, f => f.Options = ["sev1", "sev2", "sev3"]),
            Field(CoreTypes.Incident, "impacted_users", FieldType.WholeNumber),
            Field("security_incident", "breach_reported", FieldType.Boolean, f =>
                f.RequiredWhen = JsonNode.Parse("""{"==": [{"var": "ext.severity"}, "sev1"]}""")!.AsObject()),
            Field("security_incident", "detected_at", FieldType.DateTime, f => f.IsRequired = true),
            Field("security_incident", "tags", FieldType.MultiChoice, f => f.Options = ["phishing", "malware"]),
            Field("security_incident", "notes", FieldType.Text, f => f.MaxLength = 10),
            Field("security_incident", "due", FieldType.Date),
            Field("security_incident", "analyst", FieldType.Person),
        ],
        [
            Rule("security_incident", "sev1_needs_p1", """{"or": [{"!=": [{"var": "ext.severity"}, "sev1"]}, {"==": [{"var": "priority"}, 1]}]}""", "Sev1 security incidents must be P1", r => r.FieldKey = "severity"),
            Rule("security_incident", "no_downgrade", """{"!": {"and": [{"changed": "ext.severity"}, {"==": [{"previous": "ext.severity"}, "sev1"]}]}}""", "Severity can't be lowered from sev1"),
        ]);

    private static ResolvedType SecurityIncident()
    {
        Hierarchy.TryResolve("security_incident", out var type);
        return type;
    }

    private static JsonObject Record(string json) => JsonNode.Parse(json)!.AsObject();

    private static readonly string Valid = """
        {"priority": 1, "ext": {"severity": "sev1", "breach_reported": false, "detected_at": "2026-12-24T09:15:00Z", "tags": ["phishing"]}}
        """;

    [Fact]
    public void Valid_record_passes()
    {
        Assert.Empty(Validator.Validate(SecurityIncident(), Record(Valid)));
    }

    [Theory]
    [InlineData("""{"priority": 1, "ext": {"severity": "sev9", "detected_at": "2026-12-24T09:15:00Z"}}""", "ext.severity", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24"}}""", "ext.detected_at", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00"}}""", "ext.detected_at", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2"}}""", "ext.detected_at", "required")]
    [InlineData("""{"priority": 1, "ext": {"severity": "sev1", "detected_at": "2026-12-24T09:15:00Z"}}""", "ext.breach_reported", "required")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "impacted_users": 2.5}}""", "ext.impacted_users", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "tags": ["phishing", "phishing"]}}""", "ext.tags", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "notes": "far too long for ten"}}""", "ext.notes", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "due": "24/12/2026"}}""", "ext.due", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "analyst": "bob"}}""", "ext.analyst", "invalid_type")]
    [InlineData("""{"priority": 2, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z", "hacker": "x"}}""", "ext.hacker", "unknown_field")]
    [InlineData("""{"priority": 2, "ext": "not an object"}""", "ext", "invalid_type")]
    [InlineData("""{"priority": 3, "ext": {"severity": "sev1", "breach_reported": true, "detected_at": "2026-12-24T09:15:00Z"}}""", "ext.severity", "rule")]
    public void Invalid_records_report_field_and_code(string record, string path, string code)
    {
        var errors = Validator.Validate(SecurityIncident(), Record(record));

        Assert.Contains(errors, e => e.Path == path && e.Code == code);
    }

    [Fact]
    public void Rule_errors_carry_rule_key_and_message()
    {
        var errors = Validator.Validate(SecurityIncident(), Record("""{"priority": 3, "ext": {"severity": "sev1", "breach_reported": true, "detected_at": "2026-12-24T09:15:00Z"}}"""));

        var error = Assert.Single(errors);
        Assert.Equal("sev1_needs_p1", error.RuleKey);
        Assert.Equal("Sev1 security incidents must be P1", error.Message);
    }

    [Fact]
    public void Rules_can_compare_with_previous_state()
    {
        var previous = Record(Valid);
        var downgraded = Record("""{"priority": 1, "ext": {"severity": "sev2", "detected_at": "2026-12-24T09:15:00Z"}}""");

        var errors = Validator.Validate(SecurityIncident(), downgraded, previous);

        Assert.Contains(errors, e => e.RuleKey == "no_downgrade");
        Assert.DoesNotContain(Validator.Validate(SecurityIncident(), downgraded), e => e.RuleKey == "no_downgrade");
    }

    [Fact]
    public void Abstract_types_cannot_be_instantiated()
    {
        TypeHierarchy.CoreOnly.TryResolve(CoreTypes.WorkItem, out var workItem);

        Assert.Contains(Validator.Validate(workItem, Record("{}")), e => e.Code == "abstract_type");
    }

    [Fact]
    public void Text_has_a_safe_default_max_length()
    {
        var hierarchy = new TypeHierarchy([], [Field(CoreTypes.Task, "summary")], []);
        hierarchy.TryResolve(CoreTypes.Task, out var task);
        var record = new JsonObject { ["ext"] = new JsonObject { ["summary"] = new string('x', RecordValidator.DefaultTextMaxLength + 1) } };

        Assert.Contains(Validator.Validate(task, record), e => e.Path == "ext.summary");
    }

    [Fact]
    public void Broken_rule_fails_closed()
    {
        var hierarchy = new TypeHierarchy(
            [],
            [Field(CoreTypes.Task, "x", configure: f => f.RequiredWhen = JsonNode.Parse("""{"no_such_op": []}""")!.AsObject())],
            [Rule(CoreTypes.Task, "broken", """{"no_such_op": []}""")]);
        hierarchy.TryResolve(CoreTypes.Task, out var task);

        var errors = Validator.Validate(task, Record("{}"));

        Assert.Contains(errors, e => e.RuleKey == "broken");
        Assert.Contains(errors, e => e.Path == "ext.x" && e.Code == "required");
    }
}
