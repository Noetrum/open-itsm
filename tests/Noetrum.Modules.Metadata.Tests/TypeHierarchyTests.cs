using Noetrum.Modules.Metadata.Domain;
using static Noetrum.Modules.Metadata.Tests.Definitions;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class TypeHierarchyTests
{
    [Fact]
    public void Core_types_resolve_with_lineage()
    {
        Assert.True(TypeHierarchy.CoreOnly.TryResolve(CoreTypes.Server, out var server));

        Assert.Equal(["configuration_item", "hardware", "computer", "server"], server.Lineage);
        Assert.True(server.Type.IsCore);
        Assert.Equal(BaseFamily.ConfigurationItem, server.Type.Family);
    }

    [Fact]
    public void Derived_type_inherits_fields_from_every_ancestor_in_order()
    {
        var hierarchy = new TypeHierarchy(
            [Type("security_incident", CoreTypes.Incident), Type("phishing", "security_incident")],
            [
                Field(CoreTypes.WorkItem, "cost_center"),
                Field(CoreTypes.Incident, "severity"),
                Field("security_incident", "breach_reported", FieldType.Boolean),
                Field("phishing", "sender"),
            ],
            []);

        Assert.True(hierarchy.TryResolve("phishing", out var phishing));

        Assert.Equal(["work_item", "incident", "security_incident", "phishing"], phishing.Lineage);
        Assert.Equal(["cost_center", "severity", "breach_reported", "sender"], phishing.Fields.Select(f => f.Key));
        Assert.True(hierarchy.TryResolve(CoreTypes.Incident, out var incident));
        Assert.Equal(["cost_center", "severity"], incident.Fields.Select(f => f.Key));
    }

    [Fact]
    public void Derived_rule_with_same_key_overrides_and_disabled_rule_is_removed()
    {
        var hierarchy = new TypeHierarchy(
            [Type("security_incident", CoreTypes.Incident)],
            [],
            [
                Rule(CoreTypes.Incident, "needs_title", """{"!!": {"var": "title"}}"""),
                Rule(CoreTypes.Incident, "low_priority_ok", """{"<=": [{"var": "priority"}, 4]}"""),
                Rule(CoreTypes.Incident, "short_title", """{"<": [{"var": "title.length"}, 100]}"""),
                Rule("security_incident", "low_priority_ok", """{"<=": [{"var": "priority"}, 2]}""", "Security incidents must be P1 or P2"),
                Rule("security_incident", "short_title", """{"==": [1, 1]}""", configure: r => r.IsDisabled = true),
            ]);

        hierarchy.TryResolve("security_incident", out var security);
        hierarchy.TryResolve(CoreTypes.Incident, out var incident);

        Assert.Equal(["low_priority_ok", "needs_title"], security.Rules.Select(r => r.RuleKey));
        Assert.Equal("security_incident", security.Rules.Single(r => r.RuleKey == "low_priority_ok").TypeKey);
        Assert.Equal(3, incident.Rules.Count);
    }

    [Fact]
    public void Rules_are_ordered_by_priority_then_key()
    {
        var hierarchy = new TypeHierarchy(
            [],
            [],
            [
                Rule(CoreTypes.Task, "b", """{"==": [1, 1]}"""),
                Rule(CoreTypes.Task, "a", """{"==": [1, 1]}""", configure: r => r.Priority = 5),
                Rule(CoreTypes.Task, "c", """{"==": [1, 1]}"""),
            ]);

        hierarchy.TryResolve(CoreTypes.Task, out var task);

        Assert.Equal(["b", "c", "a"], task.Rules.Select(r => r.RuleKey));
    }

    [Fact]
    public void Descendants_include_indirect_children()
    {
        var hierarchy = new TypeHierarchy([Type("security_incident", CoreTypes.Incident), Type("phishing", "security_incident")], [], []);

        Assert.Equal(["incident", "phishing", "security_incident"], hierarchy.SelfAndDescendants(CoreTypes.Incident).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(InvalidGraphs))]
    public void Invalid_graphs_are_rejected(TypeDefinition[] types, string expectedMessage)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new TypeHierarchy(types, [], []));

        Assert.Contains(expectedMessage, ex.Message, StringComparison.Ordinal);
    }

    public static TheoryData<TypeDefinition[], string> InvalidGraphs() => new()
    {
        { [Type("orphan", "missing")], "unknown type 'missing'" },
        { [Type("laptop", CoreTypes.Incident, BaseFamily.ConfigurationItem)], "cannot derive" },
        { [Type(CoreTypes.Incident, CoreTypes.WorkItem)], "more than once" },
        { [Type("a", "b"), Type("b", "a")], "cyclic" },
    };

    [Fact]
    public void Duplicate_field_in_lineage_fails_resolution()
    {
        var hierarchy = new TypeHierarchy([Type("security_incident", CoreTypes.Incident)], [Field(CoreTypes.Incident, "x"), Field("security_incident", "x")], []);

        Assert.Throws<InvalidOperationException>(() => hierarchy.TryResolve("security_incident", out _));
    }
}
