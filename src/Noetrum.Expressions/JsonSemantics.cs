using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Expressions;

/// <summary>
/// JavaScript-compatible value semantics (truthiness, coercion, equality, ordering) as defined by
/// JSON Logic. The TypeScript evaluator in <c>web/packages/expressions</c> must match these rules;
/// the shared vectors in <c>spec/expressions</c> enforce that.
/// </summary>
public static class JsonSemantics
{
    public static JsonValueKind KindOf(JsonNode? node) => node is null ? JsonValueKind.Null : node.GetValueKind();

    public static bool IsTruthy(JsonNode? node) => KindOf(node) switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.False => false,
        JsonValueKind.True => true,
        JsonValueKind.Number => ToNumber(node) is var d && d != 0 && !double.IsNaN(d),
        JsonValueKind.String => node!.GetValue<string>().Length > 0,
        // JSON Logic deviates from JavaScript here: an empty array is falsy.
        JsonValueKind.Array => node!.AsArray().Count > 0,
        _ => true,
    };

    public static double ToNumber(JsonNode? node)
    {
        switch (KindOf(node))
        {
            case JsonValueKind.Null:
            case JsonValueKind.False:
                return 0;
            case JsonValueKind.True:
                return 1;
            case JsonValueKind.Number:
                return ReadDouble(node!);
            case JsonValueKind.String:
                var s = node!.GetValue<string>().Trim();
                if (s.Length == 0)
                {
                    return 0;
                }

                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : double.NaN;
            case JsonValueKind.Array:
                var array = node!.AsArray();
                return array.Count switch
                {
                    0 => 0,
                    1 => ToNumber(array[0]),
                    _ => double.NaN,
                };
            default:
                return double.NaN;
        }
    }

    public static string ToText(JsonNode? node) => KindOf(node) switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => FormatNumber(ReadDouble(node!)),
        JsonValueKind.String => node!.GetValue<string>(),
        JsonValueKind.Array => string.Join(",", node!.AsArray().Select(ToText)),
        _ => "[object Object]",
    };

    public static string FormatNumber(double value) =>
        double.IsNaN(value) ? "NaN" : value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Creates a JSON number, or <c>null</c> when the value is not representable in JSON (NaN, ±Infinity).</summary>
    public static JsonNode? FromNumber(double value) =>
        double.IsNaN(value) || double.IsInfinity(value) ? null : JsonValue.Create(value);

    /// <summary>JavaScript <c>==</c>.</summary>
    public static bool LooseEquals(JsonNode? a, JsonNode? b)
    {
        var ka = KindOf(a);
        var kb = KindOf(b);

        if (ka == JsonValueKind.Null || kb == JsonValueKind.Null)
        {
            return ka == kb;
        }

        if (IsBool(ka) || IsBool(kb))
        {
            // A boolean operand is converted to a number, then compared again.
            var na = IsBool(ka) ? JsonValue.Create(ToNumber(a)) : a;
            var nb = IsBool(kb) ? JsonValue.Create(ToNumber(b)) : b;
            return LooseEquals(na, nb);
        }

        if (ka == kb)
        {
            return ka switch
            {
                JsonValueKind.Number => ToNumber(a) == ToNumber(b),
                JsonValueKind.String => a!.GetValue<string>() == b!.GetValue<string>(),
                _ => ReferenceEquals(a, b),
            };
        }

        if (IsComposite(ka) || IsComposite(kb))
        {
            // Arrays and objects are converted to their primitive string form.
            var pa = IsComposite(ka) ? JsonValue.Create(ToText(a)) : a;
            var pb = IsComposite(kb) ? JsonValue.Create(ToText(b)) : b;
            return LooseEquals(pa, pb);
        }

        // Remaining case: number vs string.
        return ToNumber(a) == ToNumber(b);
    }

    /// <summary>JavaScript <c>===</c>.</summary>
    public static bool StrictEquals(JsonNode? a, JsonNode? b)
    {
        var ka = KindOf(a);
        var kb = KindOf(b);
        if (ka != kb)
        {
            return false;
        }

        return ka switch
        {
            JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => true,
            JsonValueKind.Number => ToNumber(a) == ToNumber(b),
            JsonValueKind.String => a!.GetValue<string>() == b!.GetValue<string>(),
            _ => ReferenceEquals(a, b),
        };
    }

    /// <summary>
    /// JavaScript relational comparison. Returns <c>null</c> when the operands are not comparable
    /// (any NaN), in which case every relational operator yields <c>false</c>.
    /// </summary>
    public static int? Compare(JsonNode? a, JsonNode? b)
    {
        var pa = IsComposite(KindOf(a)) ? JsonValue.Create(ToText(a)) : a;
        var pb = IsComposite(KindOf(b)) ? JsonValue.Create(ToText(b)) : b;

        if (KindOf(pa) == JsonValueKind.String && KindOf(pb) == JsonValueKind.String)
        {
            return Math.Sign(string.CompareOrdinal(pa!.GetValue<string>(), pb!.GetValue<string>()));
        }

        var na = ToNumber(pa);
        var nb = ToNumber(pb);
        if (double.IsNaN(na) || double.IsNaN(nb))
        {
            return null;
        }

        return na.CompareTo(nb);
    }

    /// <summary>Structural equality: numbers compare numerically, objects ignore key order.</summary>
    public static bool DeepEquals(JsonNode? a, JsonNode? b)
    {
        var ka = KindOf(a);
        if (ka != KindOf(b))
        {
            return false;
        }

        switch (ka)
        {
            case JsonValueKind.Array:
                var xa = a!.AsArray();
                var xb = b!.AsArray();
                return xa.Count == xb.Count && xa.Zip(xb).All(p => DeepEquals(p.First, p.Second));
            case JsonValueKind.Object:
                var oa = a!.AsObject();
                var ob = b!.AsObject();
                return oa.Count == ob.Count
                    && oa.All(p => ob.TryGetPropertyValue(p.Key, out var other) && DeepEquals(p.Value, other));
            default:
                return StrictEquals(a, b);
        }
    }

    /// <summary>
    /// Reads a JSON number regardless of how the node was created. Nodes built from CLR values
    /// (e.g. <c>JsonValue.Create(5)</c>) only support <c>GetValue</c> for their exact CLR type.
    /// </summary>
    private static double ReadDouble(JsonNode node)
    {
        var value = node.AsValue();
        if (value.TryGetValue(out double d))
        {
            return d;
        }

        return double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static bool IsBool(JsonValueKind kind) => kind is JsonValueKind.True or JsonValueKind.False;

    private static bool IsComposite(JsonValueKind kind) => kind is JsonValueKind.Array or JsonValueKind.Object;
}
