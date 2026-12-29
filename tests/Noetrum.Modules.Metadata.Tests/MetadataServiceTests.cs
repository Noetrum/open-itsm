using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class MetadataServiceTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly AsyncServiceScope _scope;

    public MetadataServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero)))
            .AddDbContext<MetadataDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton(JsonLogicEvaluator.CreateDefault())
            .AddSingleton<RecordValidator>()
            .AddSingleton<RuleEngine>()
            .AddSingleton<TypeRegistry>()
            .AddScoped<MetadataService>()
            .BuildServiceProvider();
        _scope = _services.CreateAsyncScope();
    }

    private MetadataService Service => _scope.ServiceProvider.GetRequiredService<MetadataService>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private async Task CreateSecurityIncidentAsync()
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest("security_incident", "Security Incident", CoreTypes.Incident), Ct);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Created_type_inherits_family_and_appears_in_listing()
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest("laptop", "Laptop", CoreTypes.Computer), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(BaseFamily.ConfigurationItem, result.Value!.Family);
        Assert.Equal(["configuration_item", "hardware", "computer", "laptop"], result.Value.Lineage);
        Assert.Contains(await Service.ListTypesAsync(Ct), t => t.Key == "laptop" && !t.IsCore);
    }

    [Theory]
    [InlineData("incident", "Dup", "work_item", MetadataErrorKind.Conflict)]
    [InlineData("new_type", "X", "no_such_parent", MetadataErrorKind.Validation)]
    [InlineData("Bad-Key", "X", "incident", MetadataErrorKind.Validation)]
    [InlineData("ok_key", "", "incident", MetadataErrorKind.Validation)]
    public async Task Invalid_type_requests_are_rejected(string key, string name, string parent, MetadataErrorKind expected)
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest(key, name, parent), Ct);

        Assert.Equal(expected, result.Error?.Kind);
    }

    [Fact]
    public async Task Field_added_to_core_type_is_inherited_by_derived_types()
    {
        await CreateSecurityIncidentAsync();

        var added = await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, Options: ["sev1", "sev2"]), Ct);
        var derived = await Service.GetTypeAsync("security_incident", Ct);

        Assert.True(added.IsSuccess);
        Assert.Contains(derived!.Fields, f => f.Key == "severity" && f.DeclaredOn == CoreTypes.Incident);
    }

    [Fact]
    public async Task Field_key_must_be_unique_across_ancestors_and_descendants()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddFieldAsync("security_incident", new AddFieldRequest("vector", "Attack vector", FieldType.Text), Ct);

        var onAncestor = await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("vector", "Vector", FieldType.Text), Ct);
        await Service.AddFieldAsync(CoreTypes.WorkItem, new AddFieldRequest("cost_center", "Cost center", FieldType.Text), Ct);
        var onDescendant = await Service.AddFieldAsync("security_incident", new AddFieldRequest("cost_center", "CC", FieldType.Text), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, onAncestor.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, onDescendant.Error?.Kind);
    }

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Invalid_field_requests_are_rejected(AddFieldRequest request, string errorField)
    {
        var result = await Service.AddFieldAsync(CoreTypes.Incident, request, Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    public static TheoryData<AddFieldRequest, string> InvalidFields() => new()
    {
        { new AddFieldRequest("sev", "Severity", FieldType.Choice), "options" },
        { new AddFieldRequest("sev", "Severity", FieldType.Choice, Options: ["a", "a"]), "options" },
        { new AddFieldRequest("name", "Name", FieldType.Text, Options: ["a"]), "options" },
        { new AddFieldRequest("ci", "CI", FieldType.Reference, ReferenceTypeKey: "nope"), "referenceTypeKey" },
        { new AddFieldRequest("count", "Count", FieldType.WholeNumber, MaxLength: 5), "maxLength" },
        { new AddFieldRequest("x", "X", FieldType.Text, RequiredWhen: Json("""{"eval": ["rm -rf"]}""")), "requiredWhen" },
        { new AddFieldRequest("x", "X", FieldType.Text, IsRequired: true, RequiredWhen: Json("""{"==": [1, 1]}""")), "requiredWhen" },
        { new AddFieldRequest("1x", "X", FieldType.Text), "key" },
    };

    [Fact]
    public async Task Field_on_unknown_type_is_not_found()
    {
        var result = await Service.AddFieldAsync("ghost", new AddFieldRequest("x", "X", FieldType.Text), Ct);

        Assert.Equal(MetadataErrorKind.NotFound, result.Error?.Kind);
    }

    [Fact]
    public async Task Derived_type_can_override_an_inherited_rule()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("priority_range", Json("""{"<=": [{"var": "priority"}, 4]}"""), "Priority 1-4"), Ct);

        var result = await Service.AddRuleAsync("security_incident", new AddRuleRequest("priority_range", Json("""{"<=": [{"var": "priority"}, 2]}"""), "Security incidents are P1-P2"), Ct);

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Value!.Rules);
        Assert.Equal("security_incident", rule.DeclaredOn);
        Assert.Equal("Security incidents are P1-P2", rule.Message);
    }

    [Fact]
    public async Task Derived_type_can_disable_an_inherited_rule_but_not_a_missing_one()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("needs_ci", Json("""{"!!": {"var": "ci"}}"""), "Pick a CI"), Ct);

        var disabled = await Service.AddRuleAsync("security_incident", new AddRuleRequest("needs_ci", Json("""{"==": [1, 1]}"""), "n/a", IsDisabled: true), Ct);
        var bogus = await Service.AddRuleAsync("security_incident", new AddRuleRequest("never_existed", Json("""{"==": [1, 1]}"""), "n/a", IsDisabled: true), Ct);

        Assert.True(disabled.IsSuccess);
        Assert.Empty(disabled.Value!.Rules);
        Assert.Equal(MetadataErrorKind.Validation, bogus.Error?.Kind);
    }

    [Fact]
    public async Task Rule_validation()
    {
        await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r1", Json("""{"==": [1, 1]}"""), "ok"), Ct);

        var duplicate = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r1", Json("""{"==": [1, 1]}"""), "again"), Ct);
        var unknownOp = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r2", Json("""{"exec": ["x"]}"""), "bad"), Ct);
        var unknownField = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r3", Json("""{"==": [1, 1]}"""), "bad", FieldKey: "nope"), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, duplicate.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Validation, unknownOp.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Validation, unknownField.Error?.Kind);
    }

    [Fact]
    public async Task Validate_record_uses_current_metadata()
    {
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, IsRequired: true, Options: ["sev1"]), Ct);

        var result = await Service.ValidateRecordAsync(CoreTypes.Incident, new ValidateRecordRequest(Json("""{"ext": {}}""")), Ct);

        Assert.False(result.Value!.IsValid);
        Assert.Contains(result.Value.Errors, e => e.Path == "ext.severity" && e.Code == "required");
    }

    private async Task AddIncidentFieldsAsync()
    {
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("impact", "Impact", FieldType.Choice, Options: ["low", "high"]), Ct);
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("score", "Score", FieldType.WholeNumber), Ct);
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("notes", "Notes", FieldType.Text), Ct);
    }

    public static TheoryData<AddRuleRequest, string> InvalidRules => new()
    {
        { new AddRuleRequest("rule_v", Message: "m"), "condition" },
        { new AddRuleRequest("rule_v", Json("""{"==": [1, 1]}""")), "message" },
        { new AddRuleRequest("rule_d", Kind: RuleKind.Default, Value: JsonValue.Create("low")), "fieldKey" },
        { new AddRuleRequest("rule_d", FieldKey: "impact", Kind: RuleKind.Default), "value" },
        { new AddRuleRequest("rule_d", FieldKey: "impact", Kind: RuleKind.Default, Value: JsonValue.Create("low"), Message: "no"), "message" },
        { new AddRuleRequest("rule_c", FieldKey: "score", Kind: RuleKind.Calculated, Value: Json("""{"nope": []}""")), "value" },
        { new AddRuleRequest("rule_r", FieldKey: "ghost", Kind: RuleKind.ReadOnly), "fieldKey" },
        { new AddRuleRequest("rule_vis", FieldKey: "notes", Kind: RuleKind.Visible), "condition" },
        { new AddRuleRequest("rule_o", FieldKey: "notes", Kind: RuleKind.AllowedOptions, AllowedOptions: ["x"]), "fieldKey" },
        { new AddRuleRequest("rule_o", FieldKey: "impact", Kind: RuleKind.AllowedOptions, AllowedOptions: ["medium"]), "allowedOptions" },
        { new AddRuleRequest("rule_o", FieldKey: "impact", Kind: RuleKind.AllowedOptions), "allowedOptions" },
        { new AddRuleRequest("rule_s", Kind: RuleKind.SetFields), "assignments" },
        { new AddRuleRequest("rule_s", Kind: RuleKind.SetFields, Assignments: Json("""{"status": "closed"}""")), "assignments" },
        { new AddRuleRequest("rule_s", Kind: RuleKind.SetFields, Assignments: Json("""{"ext.ghost": 1}""")), "assignments" },
        { new AddRuleRequest("rule_s", FieldKey: "notes", Kind: RuleKind.SetFields, Assignments: Json("""{"priority": 1}""")), "fieldKey" },
        { new AddRuleRequest("rule_s", Kind: RuleKind.SetFields, Assignments: Json("""{"priority": 1}"""), Value: JsonValue.Create(1)), "value" },
        { new AddRuleRequest("rule_x", Kind: (RuleKind)99), "kind" },
    };

    [Theory]
    [MemberData(nameof(InvalidRules))]
    public async Task Invalid_rule_definitions_are_rejected(AddRuleRequest request, string errorField)
    {
        await AddIncidentFieldsAsync();

        var result = await Service.AddRuleAsync(CoreTypes.Incident, request, Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Rules_cannot_choose_who_a_request_is_for()
    {
        var result = await Service.AddRuleAsync(CoreTypes.ServiceRequest,
            new AddRuleRequest("let_me_in", Kind: RuleKind.SetFields, Assignments: Json("""{"requestedForId": "8a3e3c62-0e0b-4d39-9d6b-6c7f4a0e1f00"}""")), Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("assignments", result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Each_rule_kind_can_be_added_and_is_returned_with_the_type()
    {
        await AddIncidentFieldsAsync();
        AddRuleRequest[] rules =
        [
            new("default_impact", FieldKey: "impact", Kind: RuleKind.Default, Value: JsonValue.Create("low")),
            new("score", FieldKey: "score", Kind: RuleKind.Calculated, Value: Json("""{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}""")),
            new("lock_notes", Json("""{"==": [{"var": "status"}, "closed"]}"""), FieldKey: "notes", Kind: RuleKind.ReadOnly),
            new("show_notes", Json("""{"!!": {"var": "ext.impact"}}"""), FieldKey: "notes", Kind: RuleKind.Visible),
            new("impact_options", FieldKey: "impact", Kind: RuleKind.AllowedOptions, AllowedOptions: ["high"], Condition: Json("""{"==": [{"var": "priority"}, 1]}""")),
            new("major", Json("""{">=": [{"var": "ext.score"}, 10]}"""), Kind: RuleKind.SetFields, Assignments: Json("""{"priority": 1, "ext.notes": "major"}""")),
        ];

        foreach (var rule in rules)
        {
            var added = await Service.AddRuleAsync(CoreTypes.Incident, rule, Ct);
            Assert.True(added.IsSuccess, $"{rule.RuleKey}: {string.Join("; ", added.Error?.Errors.SelectMany(e => e.Value) ?? [])}");
        }

        var type = await Service.GetTypeAsync(CoreTypes.Incident, Ct);
        Assert.Equal(rules.Select(r => r.RuleKey).Order(StringComparer.Ordinal), type!.Rules.Select(r => r.RuleKey).Order(StringComparer.Ordinal));
        Assert.Equal(["high"], type.Rules.Single(r => r.RuleKey == "impact_options").AllowedOptions);
    }

    [Fact]
    public async Task A_field_cannot_be_both_calculated_and_set_by_a_rule()
    {
        await CreateSecurityIncidentAsync();
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync("security_incident", new AddRuleRequest("set_score", Kind: RuleKind.SetFields, Assignments: Json("""{"ext.score": 5}""")), Ct);

        // The setter lives on a descendant, so the conflict is found through the hierarchy.
        var calculated = await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("score", FieldKey: "score", Kind: RuleKind.Calculated, Value: JsonValue.Create(1)), Ct);
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("calc_notes", FieldKey: "notes", Kind: RuleKind.Calculated, Value: JsonValue.Create("x")), Ct);
        var setter = await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("set_notes", Kind: RuleKind.SetFields, Assignments: Json("""{"ext.notes": "y"}""")), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, calculated.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, setter.Error?.Kind);
    }

    [Fact]
    public async Task An_override_must_keep_the_inherited_kind()
    {
        await CreateSecurityIncidentAsync();
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("lock_notes", FieldKey: "notes", Kind: RuleKind.ReadOnly), Ct);

        var wrongKind = await Service.AddRuleAsync("security_incident", new AddRuleRequest("lock_notes", Json("""{"==": [1, 1]}"""), "m"), Ct);
        var sameKind = await Service.AddRuleAsync("security_incident", new AddRuleRequest("lock_notes", Json("""{"==": [{"var": "priority"}, 1]}"""), FieldKey: "notes", Kind: RuleKind.ReadOnly), Ct);
        var ancestorClash = await Service.AddRuleAsync(CoreTypes.WorkItem, new AddRuleRequest("lock_notes", Json("""{"==": [1, 1]}"""), "m"), Ct);

        Assert.Contains("kind", wrongKind.Error!.Errors.Keys);
        Assert.True(sameKind.IsSuccess);
        Assert.Equal(MetadataErrorKind.Conflict, ancestorClash.Error?.Kind);
    }

    [Fact]
    public async Task Rules_are_updated_and_deleted_with_their_etag()
    {
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("default_impact", FieldKey: "impact", Kind: RuleKind.Default, Value: JsonValue.Create("low")), Ct);
        var etag = EntityTag.Format((await Service.GetRuleAsync(CoreTypes.Incident, "default_impact", Ct))!.Version);

        var missing = await Service.UpdateRuleAsync(CoreTypes.Incident, "default_impact", new UpdateRuleRequest(FieldKey: "impact", Value: JsonValue.Create("high")), null, Ct);
        var stale = await Service.UpdateRuleAsync(CoreTypes.Incident, "default_impact", new UpdateRuleRequest(FieldKey: "impact", Value: JsonValue.Create("high")), "\"999\"", Ct);
        var invalid = await Service.UpdateRuleAsync(CoreTypes.Incident, "default_impact", new UpdateRuleRequest(FieldKey: "impact"), etag, Ct);
        var updated = await Service.UpdateRuleAsync(CoreTypes.Incident, "default_impact", new UpdateRuleRequest(FieldKey: "impact", Value: JsonValue.Create("high"), Priority: 5), etag, Ct);

        Assert.Equal(MetadataErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Contains("value", invalid.Error!.Errors.Keys);
        Assert.True(updated.IsSuccess);
        Assert.Equal(("high", 5, RuleKind.Default), (updated.Value!.Rule.Value!.GetValue<string>(), updated.Value.Rule.Priority, updated.Value.Rule.Kind));
        Assert.Equal(5, (await Service.GetTypeAsync(CoreTypes.Incident, Ct))!.Rules.Single().Priority);

        var deleteWithoutEtag = await Service.DeleteRuleAsync(CoreTypes.Incident, "default_impact", null, Ct);
        var deleted = await Service.DeleteRuleAsync(CoreTypes.Incident, "default_impact", EntityTag.Format(updated.Value.Version), Ct);
        var again = await Service.DeleteRuleAsync(CoreTypes.Incident, "default_impact", etag, Ct);

        Assert.Equal(MetadataErrorKind.PreconditionRequired, deleteWithoutEtag.Error?.Kind);
        Assert.True(deleted.IsSuccess);
        Assert.Equal(MetadataErrorKind.NotFound, again.Error?.Kind);
        Assert.Empty((await Service.GetTypeAsync(CoreTypes.Incident, Ct))!.Rules);
    }

    [Fact]
    public async Task Deleting_an_override_restores_the_inherited_rule()
    {
        await CreateSecurityIncidentAsync();
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("default_impact", FieldKey: "impact", Kind: RuleKind.Default, Value: JsonValue.Create("low")), Ct);
        await Service.AddRuleAsync("security_incident", new AddRuleRequest("default_impact", Kind: RuleKind.Default, IsDisabled: true), Ct);
        Assert.Empty((await Service.GetTypeAsync("security_incident", Ct))!.Rules);

        var etag = EntityTag.Format((await Service.GetRuleAsync("security_incident", "default_impact", Ct))!.Version);
        Assert.True((await Service.DeleteRuleAsync("security_incident", "default_impact", etag, Ct)).IsSuccess);

        Assert.Equal(CoreTypes.Incident, Assert.Single((await Service.GetTypeAsync("security_incident", Ct))!.Rules).DeclaredOn);
    }

    [Fact]
    public async Task Types_can_be_renamed_with_their_etag_but_not_moved_or_made_abstract()
    {
        await CreateSecurityIncidentAsync();
        var etag = EntityTag.Format((await Service.GetTypeDefinitionAsync("security_incident", Ct))!.Version);

        var missing = await Service.UpdateTypeAsync("security_incident", new UpdateTypeRequest("Renamed"), null, Ct);
        var stale = await Service.UpdateTypeAsync("security_incident", new UpdateTypeRequest("Renamed"), "\"999\"", Ct);
        var blank = await Service.UpdateTypeAsync("security_incident", new UpdateTypeRequest(" "), etag, Ct);
        var grouping = await Service.UpdateTypeAsync("security_incident", new UpdateTypeRequest("Renamed", IsAbstract: true), etag, Ct);
        var builtIn = await Service.UpdateTypeAsync(CoreTypes.Incident, new UpdateTypeRequest("Renamed"), etag, Ct);
        var unknown = await Service.UpdateTypeAsync("nope", new UpdateTypeRequest("Renamed"), etag, Ct);
        var updated = await Service.UpdateTypeAsync("security_incident", new UpdateTypeRequest(" Renamed ", "Now described"), etag, Ct);

        Assert.Equal(MetadataErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Contains("name", blank.Error!.Errors.Keys);
        Assert.Contains("isAbstract", grouping.Error!.Errors.Keys);
        Assert.Equal(MetadataErrorKind.Conflict, builtIn.Error?.Kind);
        Assert.Equal(MetadataErrorKind.NotFound, unknown.Error?.Kind);
        Assert.True(updated.IsSuccess);
        var type = (await Service.GetTypeAsync("security_incident", Ct))!;
        Assert.Equal(("Renamed", "Now described"), (type.Name, type.Description));
    }

    [Fact]
    public async Task Fields_can_change_in_ways_that_keep_stored_values_valid()
    {
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("site", "Site", FieldType.Choice, Options: ["hq", "depot"]), Ct);
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("note", "Note", FieldType.Text, MaxLength: 50), Ct);
        var site = EntityTag.Format((await Service.GetFieldAsync(CoreTypes.Incident, "site", Ct))!.Version);
        var note = EntityTag.Format((await Service.GetFieldAsync(CoreTypes.Incident, "note", Ct))!.Version);

        var missing = await Service.UpdateFieldAsync(CoreTypes.Incident, "site", new UpdateFieldRequest("Office", Options: ["hq", "depot"]), null, Ct);
        var stale = await Service.UpdateFieldAsync(CoreTypes.Incident, "site", new UpdateFieldRequest("Office", Options: ["hq", "depot"]), "\"999\"", Ct);
        var optionRemoved = await Service.UpdateFieldAsync(CoreTypes.Incident, "site", new UpdateFieldRequest("Office", Options: ["hq"]), site, Ct);
        var shortened = await Service.UpdateFieldAsync(CoreTypes.Incident, "note", new UpdateFieldRequest("Note", MaxLength: 49), note, Ct);
        var badCondition = await Service.UpdateFieldAsync(CoreTypes.Incident, "note", new UpdateFieldRequest("Note", RequiredWhen: Json("""{"nope": 1}"""), MaxLength: 50), note, Ct);
        var elsewhere = await Service.UpdateFieldAsync(CoreTypes.Problem, "note", new UpdateFieldRequest("Note"), note, Ct);
        var updated = await Service.UpdateFieldAsync(CoreTypes.Incident, "site", new UpdateFieldRequest("Office", "Where", IsRequired: true, Options: ["lab", "hq", "depot"], SortOrder: 9), site, Ct);

        // Without a limit of its own a text field takes the usual, longer one.
        var lifted = await Service.UpdateFieldAsync(CoreTypes.Incident, "note", new UpdateFieldRequest("Note"), note, Ct);

        Assert.Equal(MetadataErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Contains("depot", optionRemoved.Error!.Errors["options"][0], StringComparison.Ordinal);
        Assert.Contains("maxLength", shortened.Error!.Errors.Keys);
        Assert.Contains("requiredWhen", badCondition.Error!.Errors.Keys);
        Assert.Equal(MetadataErrorKind.NotFound, elsewhere.Error?.Kind);
        Assert.True(updated.IsSuccess);
        Assert.True(lifted.IsSuccess);
        var field = (await Service.GetTypeAsync(CoreTypes.Incident, Ct))!.Fields.Single(f => f.Key == "site");
        Assert.Equal(("Office", "Where", true), (field.Label, field.Description, field.IsRequired));
        Assert.Equal(["lab", "hq", "depot"], field.Options);
    }

    [Fact]
    public async Task Listing_a_types_own_rules_includes_the_ones_it_switches_off()
    {
        await CreateSecurityIncidentAsync();
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("default_impact", FieldKey: "impact", Kind: RuleKind.Default, Value: JsonValue.Create("low")), Ct);
        await Service.AddRuleAsync("security_incident", new AddRuleRequest("default_impact", Kind: RuleKind.Default, IsDisabled: true), Ct);
        await Service.AddRuleAsync("security_incident", new AddRuleRequest("lock_notes", FieldKey: "notes", Priority: -1, Kind: RuleKind.ReadOnly), Ct);

        var own = await Service.ListRulesAsync("security_incident", Ct);

        Assert.Equal([("lock_notes", false), ("default_impact", true)], own!.Select(r => (r.RuleKey, r.IsDisabled)));
        Assert.Empty((await Service.ListRulesAsync(CoreTypes.Problem, Ct))!);
        Assert.Null(await Service.ListRulesAsync("nope", Ct));
    }

    [Fact]
    public async Task Validate_returns_the_record_after_rules_with_trace_and_form_state()
    {
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("score", FieldKey: "score", Kind: RuleKind.Calculated, Value: Json("""{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}""")), Ct);

        var result = await Service.ValidateRecordAsync(CoreTypes.Incident, new ValidateRecordRequest(Json("""{"priority": 3, "ext": {"impact": "high"}}""")), Ct);

        Assert.True(result.Value!.IsValid);
        Assert.Equal(10, result.Value.Record["ext"]!["score"]!.GetValue<int>());
        Assert.Equal("score", Assert.Single(result.Value.AppliedRules).RuleKey);
        Assert.Equal(["score"], result.Value.Form.ReadOnly);
    }

    [Fact]
    public async Task Dry_run_tries_a_draft_rule_without_saving_it()
    {
        await AddIncidentFieldsAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("p1_for_high", Json("""{"==": [{"var": "ext.impact"}, "high"]}"""), Kind: RuleKind.SetFields, Assignments: Json("""{"priority": 1}""")), Ct);
        var record = Json("""{"priority": 3, "ext": {"impact": "high"}}""");

        var draft = new AddRuleRequest("p1_for_high", Json("""{"==": [{"var": "ext.impact"}, "high"]}"""), Kind: RuleKind.SetFields, Assignments: Json("""{"priority": 2}"""));
        var replaced = await Service.DryRunAsync(CoreTypes.Incident, new RuleDryRunRequest(record, DraftRule: draft), Ct);
        var invalidDraft = await Service.DryRunAsync(CoreTypes.Incident, new RuleDryRunRequest(record, DraftRule: draft with { Assignments = Json("""{"status": "closed"}""") }), Ct);
        var current = await Service.DryRunAsync(CoreTypes.Incident, new RuleDryRunRequest(record), Ct);

        Assert.Equal(2, replaced.Value!.Record["priority"]!.GetValue<int>());
        Assert.Contains("draftRule.assignments", invalidDraft.Error!.Errors.Keys);
        Assert.Equal(1, current.Value!.Record["priority"]!.GetValue<int>());
        Assert.Equal(1, (await Service.GetRuleAsync(CoreTypes.Incident, "p1_for_high", Ct))!.Rule.Assignments!["priority"]!.GetValue<int>());
    }

    [Fact]
    public async Task Hiding_a_required_field_without_a_default_is_reported_as_a_warning_not_an_error()
    {
        await CreateSecurityIncidentAsync();
        await AddIncidentFieldsAsync();
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("reason", "Reason", FieldType.Text, IsRequired: true), Ct);
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("detail", "Detail", FieldType.Text, RequiredWhen: Json("""{"==": [{"var": "priority"}, 1]}""")), Ct);
        var showWhenHigh = Json("""{"==": [{"var": "ext.impact"}, "high"]}""");

        var added = await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("show_reason", showWhenHigh, FieldKey: "reason", Kind: RuleKind.Visible), Ct);
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("show_detail", showWhenHigh, FieldKey: "detail", Kind: RuleKind.Visible), Ct);
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("show_notes", showWhenHigh, FieldKey: "notes", Kind: RuleKind.Visible), Ct);

        Assert.True(added.IsSuccess);
        var warning = Assert.Single(added.Value!.Warnings);
        Assert.Equal((TypeWarnings.HiddenRequiredField, "reason", "show_reason"), (warning.Code, warning.FieldKey, warning.RuleKey));

        // Derived types inherit the warning; a required-when field is reported too; optional "notes" isn't.
        var derived = (await Service.GetTypeAsync("security_incident", Ct))!;
        Assert.Equal(["detail", "reason"], derived.Warnings.Select(w => w.FieldKey).Order(StringComparer.Ordinal));

        // A default fills the field on create, which resolves the warning.
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("default_reason", FieldKey: "reason", Kind: RuleKind.Default, Value: JsonValue.Create("n/a")), Ct);
        Assert.Equal(["detail"], (await Service.GetTypeAsync(CoreTypes.Incident, Ct))!.Warnings.Select(w => w.FieldKey));
    }
}
