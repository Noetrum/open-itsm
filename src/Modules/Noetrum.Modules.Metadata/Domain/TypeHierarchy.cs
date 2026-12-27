using System.Collections.Frozen;
using Noetrum.Modules.Metadata.Contracts;

namespace Noetrum.Modules.Metadata.Domain;

public sealed record TypeNode(string Key, string Name, string? Description, BaseFamily Family, string? ParentKey, bool IsAbstract, bool IsCore);

/// <summary>A type with everything it inherits: lineage (root first), fields, and effective rules after overrides.</summary>
public sealed record ResolvedType(
    TypeNode Type,
    IReadOnlyList<string> Lineage,
    IReadOnlyList<FieldDefinition> Fields,
    IReadOnlyList<RuleDefinition> Rules)
{
    /// <summary>The effective lifecycle; <c>null</c> for families without one (only work items have a default).</summary>
    public LifecycleSnapshot? Lifecycle { get; init; }

    /// <summary>The nearest core type in the lineage, e.g. <c>incident</c> for a derived security incident.</summary>
    public string CoreTypeKey { get; init; } = Type.Key;

    /// <summary>The ITIL fields built into <see cref="CoreTypeKey"/>, stored as columns at the record root.</summary>
    public IReadOnlyList<CoreTypeField> CoreFields => CoreTypeFields.For(CoreTypeKey);

    /// <summary>A built-in choice field's values, from its list.</summary>
    public IReadOnlyList<ListValue> ChoicesFor(CoreTypeField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.ListKey is { } listKey && Lists.TryGetValue(listKey, out var list) ? list.Values : [];
    }

    /// <summary>Value lists referenced by the type's choice fields (extension and built-in), by key.</summary>
    public IReadOnlyDictionary<string, ListSnapshot> Lists { get; init; } = new Dictionary<string, ListSnapshot>(StringComparer.Ordinal);

    /// <summary>A choice field's values: from its list, or its inline options (all active, labelled by themselves).</summary>
    public IReadOnlyList<ListValue> ChoicesFor(FieldDefinition field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.ListKey is { } listKey && Lists.TryGetValue(listKey, out var list)
            ? list.Values
            : [.. field.Options.Select((o, i) => new ListValue(o, o, i, IsActive: true))];
    }
}

/// <summary>
/// Immutable snapshot of all types (core + admin-defined) with their fields and rules.
/// Construction validates the graph so a corrupt definition fails loudly instead of silently
/// changing validation behaviour.
/// </summary>
public sealed class TypeHierarchy
{
    private readonly FrozenDictionary<string, TypeNode> _nodes;
    private readonly FrozenDictionary<string, FieldDefinition[]> _fieldsByType;
    private readonly FrozenDictionary<string, RuleDefinition[]> _rulesByType;
    private readonly FrozenDictionary<string, ListSnapshot> _lists;
    private readonly FrozenDictionary<string, LifecycleSnapshot> _lifecycles;

    public TypeHierarchy(
        IEnumerable<TypeDefinition> types,
        IEnumerable<FieldDefinition> fields,
        IEnumerable<RuleDefinition> rules,
        IEnumerable<ValueList>? lists = null,
        IEnumerable<LifecycleDefinition>? lifecycles = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rules);

        var problems = new List<string>();
        var allLists = CoreValueLists.All.ToDictionary(l => l.Key, StringComparer.Ordinal);
        foreach (var list in lists ?? [])
        {
            // An admin list can only share a core list's key if a later release added that core list. Fields
            // naming the key were pointed at the admin list, so it keeps winning; the core lifecycle holds its
            // own snapshot and is unaffected.
            if (allLists.ContainsKey(list.Key))
            {
                problems.Add($"Value list '{list.Key}' shadows a built-in list with the same key.");
            }

            allLists[list.Key] = ListSnapshot.From(list);
        }

        var nodes = CoreTypes.All.ToDictionary(
            t => t.Key,
            t => new TypeNode(t.Key, t.Name, null, t.Family, t.ParentKey, t.IsAbstract, IsCore: true),
            StringComparer.Ordinal);

        foreach (var type in types)
        {
            if (nodes.TryGetValue(type.Key, out var existing))
            {
                if (!existing.IsCore || !CoreTypes.AddedLater.Contains(type.Key))
                {
                    throw new InvalidOperationException($"Type key '{type.Key}' is defined more than once.");
                }

                // As with lists: this core type came after administrators could have used its key. Records were saved against the admin
                // type, so it keeps winning.
                problems.Add($"Type '{type.Key}' shadows a built-in type with the same key.");
            }

            nodes[type.Key] = new TypeNode(type.Key, type.Name, type.Description, type.Family, type.ParentKey, type.IsAbstract, IsCore: false);
        }

        foreach (var node in nodes.Values)
        {
            ValidateLineage(node, nodes);
        }

        _nodes = nodes.ToFrozenDictionary(StringComparer.Ordinal);
        _fieldsByType = fields
            .GroupBy(f => f.TypeKey, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.OrderBy(f => f.SortOrder).ThenBy(f => f.Key, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        _rulesByType = rules
            .GroupBy(r => r.TypeKey, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

        // A reference to a missing list (possible only if a delete raced an add) resolves to an empty list,
        // which accepts no values: the affected field or lifecycle fails closed instead of taking the whole
        // metadata model down with it.
        var lifecycleList = (lifecycles ?? []).ToList();
        var missing = _fieldsByType.Values.SelectMany(f => f).Select(f => f.ListKey)
            .Concat(lifecycleList.Select(l => l.StatusListKey))
            .OfType<string>()
            .Where(k => !allLists.ContainsKey(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        problems.AddRange(missing.Select(k => $"Value list '{k}' is referenced but does not exist; it accepts no values."));

        _lists = allLists.ToFrozenDictionary(StringComparer.Ordinal);
        _lifecycles = lifecycleList.ToFrozenDictionary(l => l.TypeKey, l => LifecycleSnapshot.From(l, ListOrEmpty(l.StatusListKey)), StringComparer.Ordinal);
        Problems = problems;
    }

    /// <summary>Inconsistencies tolerated while loading (each fails closed). Logged by the registry.</summary>
    public IReadOnlyList<string> Problems { get; }

    public static TypeHierarchy CoreOnly { get; } = new([], [], []);

    public IEnumerable<ListSnapshot> Lists => _lists.Values.OrderBy(l => l.Key, StringComparer.Ordinal);

    public bool TryGetList(string key, out ListSnapshot list) => _lists.TryGetValue(key, out list!);

    private ListSnapshot ListOrEmpty(string key) => _lists.GetValueOrDefault(key) ?? new ListSnapshot(key, key, null, isCore: false, []);

    /// <summary>The lifecycle declared directly on a type, if any.</summary>
    public bool TryGetDeclaredLifecycle(string typeKey, out LifecycleSnapshot lifecycle) => _lifecycles.TryGetValue(typeKey, out lifecycle!);

    /// <summary>Descriptions of the fields and lifecycles that use the list (empty when it is unused).</summary>
    public IReadOnlyList<string> ListUsages(string listKey) =>
        [.. _fieldsByType.Values.SelectMany(f => f).Where(f => f.ListKey == listKey).Select(f => $"field {f.TypeKey}.{f.Key}")
            .Concat(_lifecycles.Values.Where(l => l.Statuses.Key == listKey).Select(l => $"lifecycle of {l.DeclaredOn}"))
            .Concat(CoreTypeFields.ListBindings.Where(b => b.Field.ListKey == listKey).Select(b => $"built-in field {b.CoreTypeKey}.{b.Field.Path}"))
            .Concat(ReservedLists.UsedBy(listKey))];

    public IEnumerable<TypeNode> Types => _nodes.Values.OrderBy(t => t.Family).ThenBy(t => t.Key, StringComparer.Ordinal);

    public bool TryGet(string key, out TypeNode node) => _nodes.TryGetValue(key, out node!);

    /// <summary>The type itself plus every type that derives from it, directly or indirectly.</summary>
    public IReadOnlyList<string> SelfAndDescendants(string key) =>
        [.. _nodes.Values.Where(n => Lineage(n.Key).Contains(key, StringComparer.Ordinal)).Select(n => n.Key)];

    public IReadOnlyList<string> Lineage(string key)
    {
        var lineage = new List<string>();
        for (var current = _nodes[key]; ; current = _nodes[current.ParentKey])
        {
            lineage.Add(current.Key);
            if (current.ParentKey is null)
            {
                break;
            }
        }

        lineage.Reverse();
        return lineage;
    }

    /// <summary>Rules declared directly on a type, including disabled overrides.</summary>
    public IReadOnlyList<RuleDefinition> DeclaredRules(string key) => _rulesByType.GetValueOrDefault(key, []);

    public bool TryResolve(string key, out ResolvedType resolved)
    {
        if (!_nodes.TryGetValue(key, out var node))
        {
            resolved = null!;
            return false;
        }

        var lineage = Lineage(key);

        var fields = new List<FieldDefinition>();
        var fieldKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var typeKey in lineage)
        {
            foreach (var field in _fieldsByType.GetValueOrDefault(typeKey, []))
            {
                if (!fieldKeys.Add(field.Key))
                {
                    throw new InvalidOperationException($"Field '{field.Key}' is defined more than once in the lineage of '{key}'.");
                }

                fields.Add(field);
            }
        }

        // Later (more derived) definitions replace earlier ones with the same rule key.
        var rules = new Dictionary<string, RuleDefinition>(StringComparer.Ordinal);
        foreach (var typeKey in lineage)
        {
            foreach (var rule in _rulesByType.GetValueOrDefault(typeKey, []))
            {
                rules[rule.RuleKey] = rule;
            }
        }

        var effectiveRules = rules.Values
            .Where(r => !r.IsDisabled)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.RuleKey, StringComparer.Ordinal)
            .ToList();

        var lifecycle = lineage.Reverse().Select(k => _lifecycles.GetValueOrDefault(k)).FirstOrDefault(l => l is not null)
            ?? (node.Family == BaseFamily.WorkItem ? CoreLifecycles.WorkItem : null);

        var coreTypeKey = lineage.Last(k => _nodes[k].IsCore);
        resolved = new ResolvedType(node, lineage, fields, effectiveRules)
        {
            Lifecycle = lifecycle,
            CoreTypeKey = coreTypeKey,
            Lists = fields.Where(f => f.ListKey is not null)
                .Select(f => f.ListKey!)
                .Concat(CoreTypeFields.For(coreTypeKey).Select(f => f.ListKey).OfType<string>())
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(k => k, ListOrEmpty, StringComparer.Ordinal),
        };
        return true;
    }

    private static void ValidateLineage(TypeNode node, Dictionary<string, TypeNode> nodes)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { node.Key };
        var current = node;
        while (current.ParentKey is not null)
        {
            if (!nodes.TryGetValue(current.ParentKey, out var parent))
            {
                throw new InvalidOperationException($"Type '{current.Key}' derives from unknown type '{current.ParentKey}'.");
            }

            if (parent.Family != current.Family)
            {
                throw new InvalidOperationException($"Type '{current.Key}' ({current.Family}) cannot derive from '{parent.Key}' ({parent.Family}).");
            }

            if (!visited.Add(parent.Key))
            {
                throw new InvalidOperationException($"Type '{node.Key}' has a cyclic lineage.");
            }

            current = parent;
        }
    }
}
