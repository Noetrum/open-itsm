using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Operators;

/// <summary>
/// Operators that compare the pending state of a record with its prior state.
/// </summary>
public static class ChangeTrackingOperators
{
    public static OperatorRegistry AddChangeTracking(this OperatorRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        return registry
            .Add("changed", Changed)
            .Add("previous", Previous);
    }

    /// <summary>
    /// <c>{"changed": "path"}</c>: true when the value at <c>path</c> differs from its prior value.
    /// On create (no prior state) a field counts as changed when it has a non-null value.
    /// </summary>
    private static JsonNode? Changed(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var path = a.Count > 0 ? e.Evaluate(a[0], c) : null;
        var current = DataPath.Resolve(c.Data, path);

        if (c.Previous is null)
        {
            return JsonValue.Create(current is not null);
        }

        var before = DataPath.Resolve(c.Previous, path);
        return JsonValue.Create(!JsonSemantics.DeepEquals(current, before));
    }

    /// <summary><c>{"previous": ["path", default]}</c>: the prior value at <c>path</c>, like <c>var</c> over the prior state.</summary>
    private static JsonNode? Previous(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var path = a.Count > 0 ? e.Evaluate(a[0], c) : null;
        var value = DataPath.Resolve(c.Previous, path);
        if (value is not null)
        {
            return value.DeepClone();
        }

        return a.Count > 1 ? e.Evaluate(a[1], c) : null;
    }
}
