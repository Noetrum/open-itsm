using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Metadata.Tests.Definitions;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class LifecycleAndListDomainTests
{
    private static readonly RecordValidator Validator = new(JsonLogicEvaluator.CreateDefault(), NullLogger<RecordValidator>.Instance);

    internal static ValueList List(string key, params (string Key, bool Active, StateCategory? Category)[] values)
    {
        var list = new ValueList(Guid.NewGuid(), key, key);
        var order = 0;
        foreach (var (valueKey, active, category) in values)
        {
            list.Items.Add(new ValueListItem(Guid.NewGuid(), list.Id, valueKey, valueKey.ToUpperInvariant())
            {
                SortOrder = order += 10,
                IsActive = active,
                StateCategory = category,
            });
        }

        return list;
    }

    private static LifecycleDefinition Lifecycle(string typeKey, string listKey, string initial, string transitions) =>
        new(Guid.NewGuid(), typeKey, listKey, initial, JsonNode.Parse(transitions)!.AsObject());

    private static ResolvedType Resolve(TypeHierarchy hierarchy, string key)
    {
        Assert.True(hierarchy.TryResolve(key, out var resolved));
        return resolved;
    }

    private static ValueList Severities() =>
        List("severities", ("low", true, null), ("high", true, null), ("legacy", false, null));

    private static ValueList Triage() =>
        List("triage_statuses", ("triage", true, StateCategory.New), ("working", true, StateCategory.Active), ("done", true, StateCategory.Closed));

    [Theory]
    [InlineData("new", "in_progress")]
    [InlineData("new", "closed")]
    [InlineData("in_progress", "on_hold")]
    [InlineData("on_hold", "in_progress")]
    [InlineData("resolved", "in_progress")]
    [InlineData("resolved", "closed")]
    public void Core_lifecycle_allows_the_default_transitions(string from, string to) =>
        Assert.Contains(to, CoreLifecycles.WorkItem.NextStatuses(from));

    [Theory]
    [InlineData("in_progress", "new")]
    [InlineData("closed", "in_progress")]
    [InlineData("on_hold", "closed")]
    public void Core_lifecycle_rejects_other_transitions(string from, string to) =>
        Assert.DoesNotContain(to, CoreLifecycles.WorkItem.NextStatuses(from));

    [Theory]
    [InlineData("new", StateCategory.New)]
    [InlineData("in_progress", StateCategory.Active)]
    [InlineData("on_hold", StateCategory.Pending)]
    [InlineData("resolved", StateCategory.Resolved)]
    [InlineData("closed", StateCategory.Closed)]
    public void Core_statuses_map_to_fixed_categories(string status, StateCategory category)
    {
        Assert.True(CoreLifecycles.WorkItem.Statuses.TryGet(status, out var value));
        Assert.Equal(category, value.StateCategory);
    }

    [Fact]
    public void Core_lifecycle_is_sound_and_raises_no_warnings()
    {
        var lifecycle = CoreLifecycles.WorkItem;

        Assert.Null(LifecycleChecks.Validate(lifecycle.Statuses, lifecycle.InitialStatus, lifecycle.Transitions));
        Assert.Empty(TypeWarnings.For(Resolve(TypeHierarchy.CoreOnly, CoreTypes.Incident)));
        Assert.Empty(lifecycle.NextStatuses(CoreStatuses.Closed));
    }

    [Fact]
    public void Work_item_types_default_to_the_core_lifecycle_and_other_families_have_none()
    {
        Assert.Same(CoreLifecycles.WorkItem, Resolve(TypeHierarchy.CoreOnly, CoreTypes.Change).Lifecycle);
        Assert.Null(Resolve(TypeHierarchy.CoreOnly, CoreTypes.Server).Lifecycle);
    }

    [Fact]
    public void Types_inherit_the_nearest_declared_lifecycle()
    {
        var hierarchy = new TypeHierarchy(
            [Type("security_incident", CoreTypes.Incident), Type("phishing", "security_incident")],
            [],
            [],
            [Triage()],
            [Lifecycle(CoreTypes.Incident, "triage_statuses", "triage", """{"triage": ["working"], "working": ["done"]}""")]);

        var phishing = Resolve(hierarchy, "phishing").Lifecycle!;

        Assert.Equal((CoreTypes.Incident, false, "triage"), (phishing.DeclaredOn, phishing.IsCore, phishing.InitialStatus));
        Assert.Equal(["working"], phishing.NextStatuses("triage"));
        Assert.Same(CoreLifecycles.WorkItem, Resolve(hierarchy, CoreTypes.Problem).Lifecycle);
    }

    [Fact]
    public void Choice_fields_resolve_values_from_their_list()
    {
        var hierarchy = new TypeHierarchy([], [Field(CoreTypes.Incident, "severity", FieldType.Choice, f => f.ListKey = "severities")], [], [Severities()]);
        var incident = Resolve(hierarchy, CoreTypes.Incident);

        var choices = incident.ChoicesFor(incident.Fields.Single());

        Assert.Equal(["low", "high", "legacy"], choices.Select(c => c.Key));
        Assert.Equal("LOW", choices[0].Label);
        Assert.False(choices[2].IsActive);
        Assert.Equal(["field incident.severity"], hierarchy.ListUsages("severities"));
    }

    [Fact]
    public void Missing_lists_fail_closed_instead_of_breaking_the_model()
    {
        var hierarchy = new TypeHierarchy(
            [],
            [Field(CoreTypes.Incident, "severity", FieldType.Choice, f => f.ListKey = "gone")],
            [],
            [],
            [Lifecycle(CoreTypes.Problem, "gone_too", "x", "{}")]);

        var incident = Resolve(hierarchy, CoreTypes.Incident);
        var errors = Validator.Validate(incident, JsonNode.Parse("""{"ext": {"severity": "low"}}""")!.AsObject());

        Assert.Equal(2, hierarchy.Problems.Count);
        Assert.False(hierarchy.TryGetList("gone", out _));
        Assert.Contains(errors, e => e.Path == "ext.severity" && e.Code == "invalid_type");
        Assert.Empty(Resolve(hierarchy, CoreTypes.Problem).Lifecycle!.Statuses.Values);
    }

    [Fact]
    public void An_admin_list_shadowing_a_core_key_wins_and_is_reported()
    {
        var hierarchy = new TypeHierarchy([], [], [], [List(CoreValueLists.WorkItemStatus, ("custom", true, StateCategory.New))]);

        Assert.True(hierarchy.TryGetList(CoreValueLists.WorkItemStatus, out var list));
        Assert.False(list.IsCore);
        Assert.Single(hierarchy.Problems);
        Assert.Same(CoreLifecycles.WorkItem, Resolve(hierarchy, CoreTypes.Incident).Lifecycle);
    }

    private static readonly TypeHierarchy ListBacked = new(
        [],
        [
            Field(CoreTypes.Incident, "severity", FieldType.Choice, f => f.ListKey = "severities"),
            Field(CoreTypes.Incident, "tags", FieldType.MultiChoice, f => f.ListKey = "severities"),
        ],
        [],
        [Severities()]);

    [Theory]
    [InlineData("""{"ext": {"severity": "low"}}""", null, true)]
    [InlineData("""{"ext": {"severity": "LOW"}}""", null, false)]
    [InlineData("""{"ext": {"severity": "legacy"}}""", null, false)]
    [InlineData("""{"ext": {"severity": "legacy"}}""", """{"ext": {"severity": "legacy"}}""", true)]
    [InlineData("""{"ext": {"severity": "legacy"}}""", """{"ext": {"severity": "low"}}""", false)]
    [InlineData("""{"ext": {"tags": ["low", "legacy"]}}""", """{"ext": {"tags": ["legacy"]}}""", true)]
    [InlineData("""{"ext": {"tags": ["legacy"]}}""", """{"ext": {"tags": ["low"]}}""", false)]
    [InlineData("""{"ext": {"tags": ["low", "nope"]}}""", null, false)]
    public void List_backed_values_must_be_active_unless_the_record_already_had_them(string record, string? previous, bool valid)
    {
        var errors = Validator.Validate(
            Resolve(ListBacked, CoreTypes.Incident),
            JsonNode.Parse(record)!.AsObject(),
            previous is null ? null : JsonNode.Parse(previous)!.AsObject());

        Assert.Equal(valid, errors.Count == 0);
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoTransitions = new Dictionary<string, IReadOnlyList<string>>();

    [Theory]
    [InlineData("triage", """{"triage": ["working"], "working": ["done"]}""", null)]
    [InlineData("missing", "{}", "initialStatus")]
    [InlineData("done", "{}", "initialStatus")]
    [InlineData("triage", """{"bogus": ["done"]}""", "transitions")]
    [InlineData("triage", """{"triage": ["bogus"]}""", "transitions")]
    [InlineData("triage", """{"triage": ["triage"]}""", "transitions")]
    [InlineData("triage", """{"triage": ["done", "done"]}""", "transitions")]
    public void Lifecycle_checks(string initial, string transitions, string? errorField)
    {
        var parsed = JsonNode.Parse(transitions)!.AsObject()
            .ToDictionary(t => t.Key, t => (IReadOnlyList<string>)[.. t.Value!.AsArray().Select(v => v!.GetValue<string>())]);

        var problem = LifecycleChecks.Validate(ListSnapshot.From(Triage()), initial, parsed);

        Assert.Equal(errorField, problem?.Field);
    }

    [Fact]
    public void Lifecycle_statuses_need_categories_and_an_active_initial_status()
    {
        var uncategorised = ListSnapshot.From(List("plain", ("a", true, null), ("b", true, StateCategory.Closed)));
        var inactiveInitial = ListSnapshot.From(List("s", ("a", false, StateCategory.New)));

        Assert.Equal("statusListKey", LifecycleChecks.Validate(uncategorised, "b", NoTransitions)?.Field);
        Assert.Contains("inactive", LifecycleChecks.Validate(inactiveInitial, "a", NoTransitions)?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unreachable_and_unfinishable_lifecycles_are_warned_about()
    {
        var hierarchy = new TypeHierarchy(
            [],
            [],
            [],
            [Triage()],
            [Lifecycle(CoreTypes.Incident, "triage_statuses", "triage", """{"triage": ["working"]}""")]);

        var warnings = TypeWarnings.For(Resolve(hierarchy, CoreTypes.Incident));

        Assert.Equal([TypeWarnings.UnreachableStatus, TypeWarnings.NoFinalStatus], warnings.Select(w => w.Code));
        Assert.Contains("DONE", warnings[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lifecycle_info_allows_repairs_but_never_inactive_targets()
    {
        var info = new LifecycleInfo(
            "a",
            [new("a", "A", StateCategory.New, true), new("b", "B", StateCategory.Active, true), new("c", "C", StateCategory.Closed, false)],
            new Dictionary<string, IReadOnlyList<string>> { ["a"] = ["b", "c"] });

        Assert.True(info.CanTransition("a", "b"));
        Assert.False(info.CanTransition("b", "a"));
        Assert.False(info.CanTransition("a", "c"));
        Assert.True(info.CanTransition("retired", "b"));
        Assert.False(info.CanTransition("retired", "c"));
        Assert.False(info.CanTransition("a", "unknown"));
    }
}
