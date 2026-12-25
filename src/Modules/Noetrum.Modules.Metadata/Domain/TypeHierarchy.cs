using System.Collections.Frozen;

namespace Noetrum.Modules.Metadata.Domain;

public sealed record TypeNode(string Key, string Name, string? Description, BaseFamily Family, string? ParentKey, bool IsAbstract, bool IsCore);

/// <summary>A type with everything it inherits: lineage (root first), fields, and effective rules after overrides.</summary>
public sealed record ResolvedType(
    TypeNode Type,
    IReadOnlyList<string> Lineage,
    IReadOnlyList<FieldDefinition> Fields,
    IReadOnlyList<RuleDefinition> Rules);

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

    public TypeHierarchy(IEnumerable<TypeDefinition> types, IEnumerable<FieldDefinition> fields, IEnumerable<RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rules);

        var nodes = CoreTypes.All.ToDictionary(
            t => t.Key,
            t => new TypeNode(t.Key, t.Name, null, t.Family, t.ParentKey, t.IsAbstract, IsCore: true),
            StringComparer.Ordinal);

        foreach (var type in types)
        {
            if (!nodes.TryAdd(type.Key, new TypeNode(type.Key, type.Name, type.Description, type.Family, type.ParentKey, type.IsAbstract, IsCore: false)))
            {
                throw new InvalidOperationException($"Type key '{type.Key}' is defined more than once.");
            }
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
    }

    public static TypeHierarchy CoreOnly { get; } = new([], [], []);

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

        resolved = new ResolvedType(node, lineage, fields, effectiveRules);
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
