using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Operators;

/// <summary>The operators defined by the JSON Logic specification (excluding <c>log</c>).</summary>
public static class StandardOperators
{
    public static OperatorRegistry AddStandard(this OperatorRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        return registry
            // Data access
            .Add("var", Var)
            .Add("missing", Missing)
            .Add("missing_some", MissingSome)
            // Logic
            .Add("if", If)
            .Add("?:", If)
            .Add("==", (e, a, c) => Bool(JsonSemantics.LooseEquals(Arg(e, a, 0, c), Arg(e, a, 1, c))))
            .Add("!=", (e, a, c) => Bool(!JsonSemantics.LooseEquals(Arg(e, a, 0, c), Arg(e, a, 1, c))))
            .Add("===", (e, a, c) => Bool(JsonSemantics.StrictEquals(Arg(e, a, 0, c), Arg(e, a, 1, c))))
            .Add("!==", (e, a, c) => Bool(!JsonSemantics.StrictEquals(Arg(e, a, 0, c), Arg(e, a, 1, c))))
            .Add("!", (e, a, c) => Bool(!JsonSemantics.IsTruthy(Arg(e, a, 0, c))))
            .Add("!!", (e, a, c) => Bool(JsonSemantics.IsTruthy(Arg(e, a, 0, c))))
            .Add("and", And)
            .Add("or", Or)
            // Comparison (the three-argument forms of < and <= test "between")
            .Add(">", (e, a, c) => Bool(JsonSemantics.Compare(Arg(e, a, 0, c), Arg(e, a, 1, c)) > 0))
            .Add(">=", (e, a, c) => Bool(JsonSemantics.Compare(Arg(e, a, 0, c), Arg(e, a, 1, c)) >= 0))
            .Add("<", (e, a, c) => Between(e, a, c, inclusive: false))
            .Add("<=", (e, a, c) => Between(e, a, c, inclusive: true))
            // Arithmetic
            .Add("max", (e, a, c) => MinMax(e, a, c, Math.Max))
            .Add("min", (e, a, c) => MinMax(e, a, c, Math.Min))
            .Add("+", (e, a, c) => Number(EvaluateAll(e, a, c).Sum(JsonSemantics.ToNumber)))
            .Add("*", (e, a, c) => Number(EvaluateAll(e, a, c).Select(JsonSemantics.ToNumber).Aggregate(1d, (x, y) => x * y)))
            .Add("-", Subtract)
            .Add("/", (e, a, c) => Number(ToNumber(e, a, 0, c) / ToNumber(e, a, 1, c)))
            .Add("%", (e, a, c) => Number(ToNumber(e, a, 0, c) % ToNumber(e, a, 1, c)))
            // Arrays
            .Add("map", Map)
            .Add("filter", Filter)
            .Add("reduce", Reduce)
            .Add("all", All)
            .Add("some", (e, a, c) => Bool(Items(e, a, c).Any(i => e.IsTruthy(ArgRaw(a, 1), c.ForItem(i)))))
            .Add("none", (e, a, c) => Bool(!Items(e, a, c).Any(i => e.IsTruthy(ArgRaw(a, 1), c.ForItem(i)))))
            .Add("merge", Merge)
            .Add("in", In)
            // Strings
            .Add("cat", (e, a, c) => JsonValue.Create(string.Concat(EvaluateAll(e, a, c).Select(JsonSemantics.ToText))))
            .Add("substr", Substr);
    }

    private static JsonNode? Var(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var value = DataPath.Resolve(c.Data, Arg(e, a, 0, c));
        return value is null ? Arg(e, a, 1, c) : value.DeepClone();
    }

    private static JsonNode? Missing(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var keys = EvaluateAll(e, a, c);
        if (keys.Count > 0 && keys[0] is JsonArray first)
        {
            keys = [.. first];
        }

        var missing = new JsonArray();
        foreach (var key in keys)
        {
            var value = DataPath.Resolve(c.Data, key);
            if (value is null || (JsonSemantics.KindOf(value) == JsonValueKind.String && value.GetValue<string>().Length == 0))
            {
                missing.Add(key?.DeepClone());
            }
        }

        return missing;
    }

    private static JsonNode? MissingSome(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var need = JsonSemantics.ToNumber(Arg(e, a, 0, c));
        var keys = Arg(e, a, 1, c) as JsonArray ?? [];
        var missing = Missing(e, [keys], c)!.AsArray();
        return keys.Count - missing.Count >= need ? new JsonArray() : missing;
    }

    private static JsonNode? If(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var i = 0;
        for (; i < a.Count - 1; i += 2)
        {
            if (e.IsTruthy(a[i], c))
            {
                return e.Evaluate(a[i + 1], c);
            }
        }

        return i == a.Count - 1 ? e.Evaluate(a[i], c) : null;
    }

    private static JsonNode? And(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        JsonNode? current = null;
        foreach (var arg in a)
        {
            current = e.Evaluate(arg, c);
            if (!JsonSemantics.IsTruthy(current))
            {
                return current;
            }
        }

        return current;
    }

    private static JsonNode? Or(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        JsonNode? current = null;
        foreach (var arg in a)
        {
            current = e.Evaluate(arg, c);
            if (JsonSemantics.IsTruthy(current))
            {
                return current;
            }
        }

        return current;
    }

    private static JsonValue Between(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c, bool inclusive)
    {
        var values = EvaluateAll(e, a, c);
        if (values.Count < 2)
        {
            return Bool(false);
        }

        for (var i = 0; i < Math.Min(values.Count, 3) - 1; i++)
        {
            var cmp = JsonSemantics.Compare(values[i], values[i + 1]);
            if (cmp is null || (inclusive ? cmp > 0 : cmp >= 0))
            {
                return Bool(false);
            }
        }

        return Bool(true);
    }

    private static JsonNode? MinMax(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c, Func<double, double, double> pick)
    {
        var numbers = EvaluateAll(e, a, c).Select(JsonSemantics.ToNumber).ToList();
        return numbers.Count == 0 ? null : Number(numbers.Aggregate(pick));
    }

    private static JsonNode? Subtract(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c) =>
        a.Count == 1 ? Number(-ToNumber(e, a, 0, c)) : Number(ToNumber(e, a, 0, c) - ToNumber(e, a, 1, c));

    private static JsonNode? Map(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var result = new JsonArray();
        foreach (var item in Items(e, a, c))
        {
            result.Add(e.Evaluate(ArgRaw(a, 1), c.ForItem(item)));
        }

        return result;
    }

    private static JsonNode? Filter(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var result = new JsonArray();
        foreach (var item in Items(e, a, c))
        {
            if (e.IsTruthy(ArgRaw(a, 1), c.ForItem(item)))
            {
                result.Add(item?.DeepClone());
            }
        }

        return result;
    }

    private static JsonNode? Reduce(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var accumulator = Arg(e, a, 2, c);
        foreach (var item in Items(e, a, c))
        {
            var scope = new JsonObject
            {
                ["current"] = item?.DeepClone(),
                ["accumulator"] = accumulator,
            };
            accumulator = e.Evaluate(ArgRaw(a, 1), c.ForItem(scope));
        }

        return accumulator;
    }

    private static JsonNode? All(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var items = Items(e, a, c);
        return Bool(items.Count > 0 && items.All(i => e.IsTruthy(ArgRaw(a, 1), c.ForItem(i))));
    }

    private static JsonNode? Merge(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var result = new JsonArray();
        foreach (var value in EvaluateAll(e, a, c))
        {
            if (value is JsonArray inner)
            {
                foreach (var item in inner)
                {
                    result.Add(item?.DeepClone());
                }
            }
            else
            {
                result.Add(value);
            }
        }

        return result;
    }

    private static JsonNode? In(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var needle = Arg(e, a, 0, c);
        return Arg(e, a, 1, c) switch
        {
            JsonArray haystack => Bool(haystack.Any(item => JsonSemantics.StrictEquals(item, needle))),
            JsonValue v when v.GetValueKind() == JsonValueKind.String =>
                Bool(v.GetValue<string>().Contains(JsonSemantics.ToText(needle), StringComparison.Ordinal)),
            _ => Bool(false),
        };
    }

    private static JsonNode? Substr(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> a, EvaluationContext c)
    {
        var text = JsonSemantics.ToText(Arg(e, a, 0, c));
        var start = (int)JsonSemantics.ToNumber(Arg(e, a, 1, c));
        if (start < 0)
        {
            start = Math.Max(0, text.Length + start);
        }

        start = Math.Min(start, text.Length);
        var remaining = text.Length - start;

        if (a.Count < 3)
        {
            return JsonValue.Create(text[start..]);
        }

        var length = (int)JsonSemantics.ToNumber(Arg(e, a, 2, c));
        length = length < 0 ? Math.Max(0, remaining + length) : Math.Min(length, remaining);
        return JsonValue.Create(text.Substring(start, length));
    }

    private static JsonNode? ArgRaw(IReadOnlyList<JsonNode?> args, int index) => index < args.Count ? args[index] : null;

    private static JsonNode? Arg(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> args, int index, EvaluationContext c) =>
        index < args.Count ? e.Evaluate(args[index], c) : null;

    private static double ToNumber(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> args, int index, EvaluationContext c) =>
        JsonSemantics.ToNumber(Arg(e, args, index, c));

    private static List<JsonNode?> EvaluateAll(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> args, EvaluationContext c) =>
        [.. args.Select(arg => e.Evaluate(arg, c))];

    private static List<JsonNode?> Items(JsonLogicEvaluator e, IReadOnlyList<JsonNode?> args, EvaluationContext c) =>
        Arg(e, args, 0, c) is JsonArray array ? [.. array] : [];

    private static JsonValue Bool(bool value) => JsonValue.Create(value);

    private static JsonNode? Number(double value) => JsonSemantics.FromNumber(value);
}
