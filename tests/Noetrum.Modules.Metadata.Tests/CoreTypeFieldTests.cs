using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;
using static Noetrum.Modules.Metadata.Tests.Definitions;

namespace Noetrum.Modules.Metadata.Tests;

/// <summary>The ITIL fields built into incidents, requests, problems and changes: per core type, validated at the record root.</summary>
public sealed class CoreTypeFieldTests
{
    private static readonly RecordValidator Validator = new(JsonLogicEvaluator.CreateDefault(), NullLogger<RecordValidator>.Instance);

    private static ValueList List(string key, params (string Key, bool Active, string? Parent)[] items)
    {
        var list = new ValueList(Guid.NewGuid(), key, key);
        list.Items.AddRange(items.Select((i, n) => new ValueListItem(Guid.NewGuid(), list.Id, i.Key, i.Key) { SortOrder = n, IsActive = i.Active, ParentKey = i.Parent }));
        return list;
    }

    private static readonly TypeHierarchy Hierarchy = new(
        [Type("security_incident", CoreTypes.Incident)],
        [],
        [],
        [
            List(CoreTypeFields.Lists.IncidentCategory, ("hardware", true, null), ("network", true, null), ("legacy", false, null)),
            List(CoreTypeFields.Lists.IncidentSubcategory, ("laptop", true, "hardware"), ("vpn", true, "network"), ("anything", true, null)),
            List(CoreTypeFields.Lists.Channel, ("phone", true, null)),
            List(CoreTypeFields.Lists.IncidentResolution, ("solved", true, null)),
            List(CoreTypeFields.Lists.ProblemResolution, ("root_cause_fixed", true, null)),
            List(CoreTypeFields.Lists.ChangeCategory, ("network", true, null)),
            List(CoreTypeFields.Lists.ChangeType, ("normal", true, null)),
            List(CoreTypeFields.Lists.ChangeClosure, ("successful", true, null)),
        ]);

    [Theory]
    [InlineData(CoreTypeFields.Lists.IncidentSubcategory, CoreTypeFields.Lists.IncidentCategory)]
    [InlineData(CoreTypeFields.Lists.RequestSubcategory, CoreTypeFields.Lists.RequestCategory)]
    [InlineData(CoreTypeFields.Lists.IncidentCategory, null)]
    [InlineData("made_by_an_admin", null)]
    public void Dependent_lists_name_the_list_their_values_belong_under(string listKey, string? parent) =>
        Assert.Equal(parent, CoreTypeFields.ParentListOf(listKey));

    private static ResolvedType Resolve(string key)
    {
        Assert.True(Hierarchy.TryResolve(key, out var type));
        return type;
    }

    private static IReadOnlyList<FieldError> Check(string typeKey, string json, string? previous = null) =>
        Validator.Validate(Resolve(typeKey), JsonNode.Parse(json)!.AsObject(), previous is null ? null : JsonNode.Parse(previous)!.AsObject());

    [Fact]
    public void Derived_types_have_their_core_types_fields()
    {
        Assert.Equal(CoreTypes.Incident, Resolve("security_incident").CoreTypeKey);
        Assert.Contains(Resolve("security_incident").CoreFields, f => f.Path == CoreTypeFields.Severity);
        Assert.DoesNotContain(Resolve(CoreTypes.ServiceRequest).CoreFields, f => f.Path == CoreTypeFields.Severity);
        Assert.Contains(Resolve(CoreTypes.ServiceRequest).CoreFields, f => f.Path == CoreTypeFields.RequestedForId);
        Assert.Empty(Resolve(CoreTypes.Task).CoreFields);
    }

    [Fact]
    public void Valid_incident_fields_pass()
    {
        Assert.Empty(Check("security_incident", """
            {"category": "hardware", "subcategory": "laptop", "channel": "phone", "severity": 1, "impact": 2, "urgency": 3,
             "majorIncident": true, "resolutionCode": "solved", "resolutionNotes": "Replaced the disk.", "requestedForId": null}
            """));
    }

    [Theory]
    [InlineData("""{"category": "cooking"}""", "category")]
    [InlineData("""{"category": 3}""", "category")]
    [InlineData("""{"category": "legacy"}""", "category")]
    [InlineData("""{"category": "network", "subcategory": "laptop"}""", "subcategory")]
    [InlineData("""{"subcategory": "laptop"}""", "subcategory")]
    [InlineData("""{"severity": 5}""", "severity")]
    [InlineData("""{"severity": 0}""", "severity")]
    [InlineData("""{"severity": "1"}""", "severity")]
    [InlineData("""{"impact": 4}""", "impact")]
    [InlineData("""{"majorIncident": "yes"}""", "majorIncident")]
    [InlineData("""{"resolutionNotes": 12}""", "resolutionNotes")]
    public void Invalid_incident_fields_are_refused(string json, string path)
    {
        var error = Assert.Single(Check(CoreTypes.Incident, json));
        Assert.Equal((path, "invalid_type"), (error.Path, error.Code));
    }

    [Fact]
    public void Resolution_notes_are_capped()
    {
        var notes = new string('x', CoreTypeFields.ResolutionNotesMaxLength + 1);
        Assert.Equal("resolutionNotes", Assert.Single(Check(CoreTypes.Incident, $$"""{"resolutionNotes": "{{notes}}"}""")).Path);
        Assert.Empty(Check(CoreTypes.Incident, $$"""{"resolutionNotes": "{{notes[1..]}}"}"""));
    }

    [Fact]
    public void Subcategories_without_a_parent_fit_any_category()
    {
        Assert.Empty(Check(CoreTypes.Incident, """{"category": "network", "subcategory": "anything"}"""));
    }

    [Fact]
    public void A_deactivated_choice_stays_valid_only_on_records_that_already_had_it()
    {
        Assert.Empty(Check(CoreTypes.Incident, """{"category": "legacy", "severity": 2}""", previous: """{"category": "legacy", "severity": 3}"""));
        Assert.Single(Check(CoreTypes.Incident, """{"category": "legacy"}""", previous: """{"category": "hardware"}"""));
    }

    [Theory]
    [InlineData(CoreTypes.ServiceRequest, """{"severity": 1}""", "severity")]
    [InlineData(CoreTypes.ServiceRequest, """{"majorIncident": false}""", "majorIncident")]
    [InlineData(CoreTypes.Incident, """{"requestedForId": "8a3e3c62-0e0b-4d39-9d6b-6c7f4a0e1f00"}""", "requestedForId")]
    [InlineData(CoreTypes.Incident, """{"dueAt": "2026-12-31T17:00:00Z"}""", "dueAt")]
    [InlineData(CoreTypes.Task, """{"category": "hardware"}""", "category")]
    public void Fields_of_other_core_types_are_refused(string typeKey, string json, string path)
    {
        var error = Assert.Single(Check(typeKey, json));
        Assert.Equal((path, "unknown_field"), (error.Path, error.Code));
    }

    [Theory]
    [InlineData("""{"requestedForId": "not-a-guid"}""", "requestedForId")]
    [InlineData("""{"dueAt": "2026-12-31T17:00:00"}""", "dueAt")]
    [InlineData("""{"dueAt": "next week"}""", "dueAt")]
    public void Invalid_request_fields_are_refused(string json, string path)
    {
        var error = Assert.Single(Check(CoreTypes.ServiceRequest, json));
        Assert.Equal((path, "invalid_type"), (error.Path, error.Code));
    }

    [Fact]
    public void Lists_behind_built_in_fields_count_as_used()
    {
        Assert.Contains("built-in field incident.category", Hierarchy.ListUsages(CoreTypeFields.Lists.IncidentCategory));
        Assert.Contains("built-in field service_request.channel", Hierarchy.ListUsages(CoreTypeFields.Lists.Channel));
    }

    [Fact]
    public void Valid_problem_and_change_fields_pass()
    {
        Assert.Empty(Check(CoreTypes.Problem, """
            {"category": "network", "subcategory": "vpn", "impact": 1, "urgency": 2, "rootCause": "Expired certificate.",
             "workaround": "Reconnect.", "knownError": true, "resolutionCode": "root_cause_fixed"}
            """));
        Assert.Empty(Check(CoreTypes.Change, """
            {"category": "network", "changeType": "normal", "risk": 2, "impact": 3, "plannedStartAt": "2027-01-09T22:00:00Z",
             "plannedEndAt": "2027-01-09T23:00:00+01:00", "implementationPlan": "Swap the firewall.", "backoutPlan": "Swap back.",
             "testPlan": "Ping.", "resolutionCode": "successful"}
            """));
    }

    [Theory]
    [InlineData(CoreTypes.Problem, """{"severity": 1}""", "severity")]
    [InlineData(CoreTypes.Problem, """{"channel": "phone"}""", "channel")]
    [InlineData(CoreTypes.Change, """{"subcategory": "vpn"}""", "subcategory")]
    [InlineData(CoreTypes.Change, """{"urgency": 1}""", "urgency")]
    [InlineData(CoreTypes.Incident, """{"risk": 1}""", "risk")]
    [InlineData(CoreTypes.ServiceRequest, """{"rootCause": "x"}""", "rootCause")]
    public void Problem_and_change_fields_belong_to_their_types(string typeKey, string json, string path)
    {
        var error = Assert.Single(Check(typeKey, json));
        Assert.Equal((path, "unknown_field"), (error.Path, error.Code));
    }

    [Theory]
    [InlineData(CoreTypes.Problem, """{"resolutionCode": "solved"}""", "resolutionCode")]
    [InlineData(CoreTypes.Change, """{"changeType": "whenever"}""", "changeType")]
    [InlineData(CoreTypes.Change, """{"risk": 4}""", "risk")]
    [InlineData(CoreTypes.Change, """{"plannedStartAt": "tomorrow"}""", "plannedStartAt")]
    [InlineData(CoreTypes.Change, """{"knownError": true}""", "knownError")]
    public void Invalid_problem_and_change_fields_are_refused(string typeKey, string json, string path)
    {
        var error = Assert.Single(Check(typeKey, json));
        Assert.Equal(path, error.Path);
    }

    [Fact]
    public void A_change_cant_end_before_it_starts()
    {
        var error = Assert.Single(Check(CoreTypes.Change, """{"plannedStartAt": "2027-01-09T22:00:00Z", "plannedEndAt": "2027-01-09T22:59:00+01:00"}"""));
        Assert.Equal(("plannedEndAt", "Planned end can't be before planned start."), (error.Path, error.Message));
        Assert.Empty(Check(CoreTypes.Change, """{"plannedStartAt": "2027-01-09T22:00:00Z", "plannedEndAt": "2027-01-09T22:00:00Z"}"""));
        Assert.Empty(Check(CoreTypes.Change, """{"plannedEndAt": "2020-01-01T00:00:00Z"}"""));

        // A bad start is reported once, on the start.
        Assert.Equal("plannedStartAt", Assert.Single(Check(CoreTypes.Change, """{"plannedStartAt": "soon", "plannedEndAt": "2020-01-01T00:00:00Z"}""")).Path);
    }

    [Fact]
    public void A_path_has_the_same_kind_on_every_core_type()
    {
        foreach (var path in CoreTypeFields.AllPaths)
        {
            var kinds = CoreTypes.All.SelectMany(t => CoreTypeFields.For(t.Key)).Where(f => f.Path == path).Select(f => f.Kind).Distinct();
            Assert.Equal(CoreTypeFields.KindOf(path), Assert.Single(kinds));
        }
    }

    [Fact]
    public void Problems_share_the_incident_categories()
    {
        Assert.Contains("built-in field problem.category", Hierarchy.ListUsages(CoreTypeFields.Lists.IncidentCategory));
        Assert.Contains("built-in field change.changeType", Hierarchy.ListUsages(CoreTypeFields.Lists.ChangeType));
    }
}
