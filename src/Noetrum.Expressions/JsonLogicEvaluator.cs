using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Noetrum.Expressions.Operators;

namespace Noetrum.Expressions;

/// <summary>
/// Evaluates JSON Logic rules (https://jsonlogic.com) plus Noetrum-specific operators.
/// Instances are immutable and thread-safe; register one as a singleton.
/// </summary>
public sealed class JsonLogicEvaluator
{
    private readonly FrozenDictionary<string, JsonLogicOperator> _operators;

    public JsonLogicEvaluator(IReadOnlyDictionary<string, JsonLogicOperator> operators)
    {
        ArgumentNullException.ThrowIfNull(operators);
        _operators = operators.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public IEnumerable<string> OperatorNames => _operators.Keys;

    /// <summary>Standard JSON Logic operators plus <c>changed</c> and <c>previous</c>.</summary>
    public static JsonLogicEvaluator CreateDefault() => new OperatorRegistry().AddStandard().AddChangeTracking().Build();

    public JsonNode? Evaluate(JsonNode? rule, EvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (rule is JsonArray array)
        {
            var result = new JsonArray();
            foreach (var item in array)
            {
                result.Add(Evaluate(item, context));
            }

            return result;
        }

        if (!TryGetOperation(rule, out var name, out var args))
        {
            // Literals (and objects that are not a single-key operation) evaluate to themselves.
            return rule?.DeepClone();
        }

        if (!_operators.TryGetValue(name, out var op))
        {
            throw new JsonLogicException($"Unrecognized operation '{name}'.");
        }

        return op(this, args, context);
    }

    public bool IsTruthy(JsonNode? rule, EvaluationContext context) => JsonSemantics.IsTruthy(Evaluate(rule, context));

    /// <summary>Returns every operator name used in <paramref name="rule"/> that this evaluator does not know.</summary>
    public IReadOnlyList<string> FindUnknownOperators(JsonNode? rule)
    {
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        Walk(rule);
        return [.. unknown];

        void Walk(JsonNode? node)
        {
            if (node is JsonArray items)
            {
                foreach (var item in items)
                {
                    Walk(item);
                }

                return;
            }

            if (TryGetOperation(node, out var name, out var args))
            {
                if (!_operators.ContainsKey(name))
                {
                    unknown.Add(name);
                }

                foreach (var arg in args)
                {
                    Walk(arg);
                }
            }
        }
    }

    internal static bool TryGetOperation(JsonNode? rule, out string name, out IReadOnlyList<JsonNode?> args)
    {
        if (rule is JsonObject obj && obj.Count == 1)
        {
            var (key, value) = obj.First();
            name = key;
            args = value is JsonArray list ? [.. list] : [value];
            return true;
        }

        name = string.Empty;
        args = [];
        return false;
    }
}
