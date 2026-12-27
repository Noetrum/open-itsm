using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Queries;

/// <summary>
/// Translates the queryable subset of JSON Logic into a LINQ predicate that EF Core can turn into SQL.
/// </summary>
/// <remarks>
/// Unlike the in-memory evaluator, translation is <em>strictly typed</em>: literals are converted to
/// the mapped member's type, and a literal that cannot be converted is a translation error rather
/// than a JavaScript-style coercion. Supported operators: <c>var</c>, <c>and</c>, <c>or</c>,
/// <c>!</c>, <c>!!</c>, <c>==</c>, <c>!=</c>, <c>===</c>, <c>!==</c>, <c>&gt;</c>, <c>&gt;=</c>,
/// <c>&lt;</c>, <c>&lt;=</c> (including the three-argument "between" form) and <c>in</c>, plus the query-only
/// <c>{"contains": [{"var": "title"}, "vpn"]}</c>, which finds text in a text field whatever its case (<c>in</c> is exact).
/// Date fields can also be compared with times relative to now: <c>{"ago": [3, "days"]}</c> and
/// <c>{"fromNow": [2, "hours"]}</c>, in minutes, hours, days or weeks. These are resolved once, when the
/// query is translated, so the caller supplies the current time.
/// </remarks>
public static class JsonLogicQueryTranslator
{
    private static readonly MethodInfo StringCompare =
        typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

    private static readonly MethodInfo StringContains =
        typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;

    private static readonly MethodInfo StringToLower = typeof(string).GetMethod(nameof(string.ToLower), [])!;

    private static readonly MethodInfo EnumerableContains =
        typeof(Enumerable).GetMethods().Single(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2);

    /// <summary>The largest relative time accepted, so a typo can't overflow the date range.</summary>
    public const int MaxRelativeDays = 36500;

    /// <param name="now">The time <c>ago</c> and <c>fromNow</c> are relative to; without it they're refused.</param>
    public static Expression<Func<T, bool>> ToPredicate<T>(JsonNode? rule, FieldMap<T> fields, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(fields);

        var row = Expression.Parameter(typeof(T), "row");
        var body = new Translator<T>(row, fields, now).Boolean(rule);
        return Expression.Lambda<Func<T, bool>>(body, row);
    }

    /// <summary>Returns <c>true</c> if <paramref name="rule"/> can be translated with <paramref name="fields"/>.</summary>
    public static bool CanTranslate<T>(JsonNode? rule, FieldMap<T> fields, out string? error, DateTimeOffset? now = null)
    {
        try
        {
            ToPredicate(rule, fields, now);
            error = null;
            return true;
        }
        catch (JsonLogicException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private sealed class Translator<T>(ParameterExpression row, FieldMap<T> fields, DateTimeOffset? now)
    {
        public Expression Boolean(JsonNode? rule)
        {
            if (rule is JsonValue value && JsonSemantics.KindOf(value) is JsonValueKind.True or JsonValueKind.False)
            {
                return Expression.Constant(value.GetValue<bool>());
            }

            if (!JsonLogicEvaluator.TryGetOperation(rule, out var name, out var args))
            {
                throw new JsonLogicException($"'{rule?.ToJsonString()}' is not a boolean condition.");
            }

            return name switch
            {
                "and" => Fold(args, Expression.AndAlso, defaultValue: true),
                "or" => Fold(args, Expression.OrElse, defaultValue: false),
                "!" => Expression.Not(Boolean(Single(name, args))),
                "!!" => Boolean(Single(name, args)),
                "==" or "===" => Compare(name, args, ExpressionType.Equal),
                "!=" or "!==" => Compare(name, args, ExpressionType.NotEqual),
                ">" => Compare(name, args, ExpressionType.GreaterThan),
                ">=" => Compare(name, args, ExpressionType.GreaterThanOrEqual),
                "<" => Between(name, args, ExpressionType.LessThan),
                "<=" => Between(name, args, ExpressionType.LessThanOrEqual),
                "in" => In(args),
                "contains" => Contains(args),
                "var" when Document(rule) is { } document => document.Access.Compare(row, document.Key, "==", JsonValue.Create(true)),
                "var" => AsBoolean(Operand(rule, null)),
                _ => throw new JsonLogicException($"Operator '{name}' cannot be used in queries."),
            };
        }

        private Expression Fold(IReadOnlyList<JsonNode?> args, Func<Expression, Expression, BinaryExpression> combine, bool defaultValue)
        {
            if (args.Count == 0)
            {
                return Expression.Constant(defaultValue);
            }

            return args.Select(Boolean).Aggregate((left, right) => combine(left, right));
        }

        private Expression Between(string name, IReadOnlyList<JsonNode?> args, ExpressionType op)
        {
            if (args.Count != 3)
            {
                return Compare(name, args, op);
            }

            return Expression.AndAlso(Compare(name, [args[0], args[1]], op), Compare(name, [args[1], args[2]], op));
        }

        private Expression Compare(string name, IReadOnlyList<JsonNode?> args, ExpressionType op)
        {
            if (args.Count != 2)
            {
                throw new JsonLogicException($"Operator '{name}' requires two operands in queries.");
            }

            if (Document(args[0]) is { } leftDocument)
            {
                return CompareDocument(leftDocument, name, op, args[1]);
            }

            if (Document(args[1]) is { } rightDocument)
            {
                return CompareDocument(rightDocument, name, Flip(op), args[0]);
            }

            // Resolve fields first so literals can be converted to the field's type.
            var leftIsField = IsVar(args[0]);
            var rightIsField = IsVar(args[1]);
            if (!leftIsField && !rightIsField)
            {
                throw new JsonLogicException($"Operator '{name}' must reference at least one field in queries.");
            }

            var left = leftIsField ? Operand(args[0], null) : null;
            var right = Operand(args[1], left?.Type);
            left ??= Operand(args[0], right.Type);

            (left, right) = Unify(left, right);

            if (left.Type == typeof(string) && op is not (ExpressionType.Equal or ExpressionType.NotEqual))
            {
                var compare = Expression.Call(StringCompare, left, right);
                return Expression.MakeBinary(op, compare, Expression.Constant(0));
            }

            return Expression.MakeBinary(op, left, right);
        }

        private Expression In(IReadOnlyList<JsonNode?> args)
        {
            if (args.Count != 2)
            {
                throw new JsonLogicException("Operator 'in' requires two operands in queries.");
            }

            if (Document(args[0]) is { } tested && args[1] is JsonArray candidates)
            {
                return InDocument(tested, candidates);
            }

            // A list field holding the value, or a text field with the text in it.
            if (Document(args[1]) is { } searched)
            {
                var item = Scalar(args[0], "in");
                var inList = searched.Access.ListContains(row, searched.Key, item);
                return item.GetValueKind() == JsonValueKind.String
                    ? Expression.OrElse(inList, searched.Access.TextContains(row, searched.Key, item.GetValue<string>(), ignoreCase: false))
                    : inList;
            }

            // {"in": [{"var": "category"}, ["A", "B"]]} => new[] { "A", "B" }.Contains(row.Category)
            if (IsVar(args[0]) && args[1] is JsonArray options)
            {
                var field = Operand(args[0], null);
                var elementType = field.Type;
                var values = Array.CreateInstance(elementType, options.Count);
                for (var i = 0; i < options.Count; i++)
                {
                    values.SetValue(ConvertLiteral(options[i], elementType), i);
                }

                return Expression.Call(EnumerableContains.MakeGenericMethod(elementType), Expression.Constant(values), field);
            }

            // {"in": ["abc", {"var": "title"}]} => row.Title.Contains("abc")
            if (IsVar(args[1]))
            {
                var field = Operand(args[1], null);
                if (field.Type != typeof(string))
                {
                    throw new JsonLogicException("Substring 'in' requires a string field.");
                }

                var needle = Operand(args[0], typeof(string));
                return Expression.AndAlso(
                    Expression.NotEqual(field, Expression.Constant(null, typeof(string))),
                    Expression.Call(field, StringContains, needle));
            }

            throw new JsonLogicException("Operator 'in' must test a field against a literal array, or a literal against a string field.");
        }

        /// <summary><c>{"contains": [{"var": "title"}, "vpn"]}</c>, ignoring case.</summary>
        private Expression Contains(IReadOnlyList<JsonNode?> args)
        {
            if (args.Count != 2 || !IsVar(args[0]) || JsonSemantics.KindOf(args[1]) != JsonValueKind.String)
            {
                throw new JsonLogicException("Operator 'contains' takes a field and the text to find in it.");
            }

            var text = (string)ConvertLiteral(args[1], typeof(string))!;
            if (Document(args[0]) is { } document)
            {
                return document.Access.TextContains(row, document.Key, text, ignoreCase: true);
            }

            var field = Operand(args[0], null);
            if (field.Type != typeof(string))
            {
                throw new JsonLogicException("Operator 'contains' requires a text field.");
            }

            return Expression.AndAlso(
                Expression.NotEqual(field, Expression.Constant(null, typeof(string))),
                Expression.Call(Expression.Call(field, StringToLower), StringContains, Parameterized(text.ToLowerInvariant())));
        }

        private (JsonDocumentAccess<T> Access, string Key)? Document(JsonNode? node) =>
            JsonLogicEvaluator.TryGetOperation(node, out var name, out var args) && name == "var"
                && args.Count == 1 && args[0] is JsonValue path && JsonSemantics.KindOf(path) == JsonValueKind.String
                ? fields.ResolveDocument(path.GetValue<string>())
                : null;

        private Expression CompareDocument((JsonDocumentAccess<T> Access, string Key) field, string name, ExpressionType op, JsonNode? value)
        {
            var (access, key) = field;
            var equality = op is ExpressionType.Equal or ExpressionType.NotEqual;
            if (value is null)
            {
                return op switch
                {
                    ExpressionType.Equal => Expression.Not(access.HasValue(row, key)),
                    ExpressionType.NotEqual => access.HasValue(row, key),
                    _ => throw new JsonLogicException($"Operator '{name}' can't be used with null."),
                };
            }

            var isRelative = JsonLogicEvaluator.TryGetOperation(value, out var operation, out _) && operation is "ago" or "fromNow";
            if (isRelative || (JsonSemantics.KindOf(value) == JsonValueKind.String && JsonDocumentAccess.IsTime(value.GetValue<string>())))
            {
                // A parameter rather than a literal, which would be read in the database session's time zone.
                var moment = isRelative
                    ? Operand(value, typeof(DateTimeOffset))
                    : Parameterized(((DateTimeOffset)ConvertLiteral(value, typeof(DateTimeOffset))!).ToUniversalTime());
                var (left, right) = Unify(access.Time(row, key), moment);
                return Expression.MakeBinary(op, left, right);
            }

            var scalar = Scalar(value, name);
            if (!equality && scalar.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                throw new JsonLogicException($"Operator '{name}' can't be used with true or false.");
            }

            // "Is not" is the opposite of "is", so items without the field match it, as they do for built-in fields.
            return op switch
            {
                ExpressionType.Equal => access.Compare(row, key, "==", scalar),
                ExpressionType.NotEqual => Expression.Not(access.Compare(row, key, "==", scalar)),
                ExpressionType.GreaterThan => access.Compare(row, key, ">", scalar),
                ExpressionType.GreaterThanOrEqual => access.Compare(row, key, ">=", scalar),
                ExpressionType.LessThan => access.Compare(row, key, "<", scalar),
                _ => access.Compare(row, key, "<=", scalar),
            };
        }

        private Expression InDocument((JsonDocumentAccess<T> Access, string Key) field, JsonArray candidates)
        {
            var values = new JsonArray([.. candidates.Where(c => c is not null).Select(c => Scalar(c, "in").DeepClone())]);
            var matches = field.Access.EqualsAny(row, field.Key, values);
            return values.Count == candidates.Count ? matches : Expression.OrElse(matches, Expression.Not(field.Access.HasValue(row, field.Key)));
        }

        private static JsonNode Scalar(JsonNode? node, string name)
        {
            switch (JsonSemantics.KindOf(node))
            {
                case JsonValueKind.String:
                    // Also refuses text the database can't hold.
                    return JsonValue.Create((string)ConvertLiteral(node, typeof(string))!);
                case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                    return node!;
                default:
                    throw new JsonLogicException($"Operator '{name}' can only compare this field with text, a number, true or false.");
            }
        }

        private static ExpressionType Flip(ExpressionType op) => op switch
        {
            ExpressionType.GreaterThan => ExpressionType.LessThan,
            ExpressionType.GreaterThanOrEqual => ExpressionType.LessThanOrEqual,
            ExpressionType.LessThan => ExpressionType.GreaterThan,
            ExpressionType.LessThanOrEqual => ExpressionType.GreaterThanOrEqual,
            _ => op,
        };

        private Expression Operand(JsonNode? node, Type? targetType)
        {
            if (IsVar(node))
            {
                JsonLogicEvaluator.TryGetOperation(node, out _, out var args);
                if (args.Count == 0 || args[0] is not JsonValue pathValue || JsonSemantics.KindOf(pathValue) != JsonValueKind.String)
                {
                    throw new JsonLogicException("Queries require 'var' with a literal string path.");
                }

                if (args.Count > 1)
                {
                    throw new JsonLogicException("Queries do not support 'var' default values.");
                }

                var path = pathValue.GetValue<string>();
                return fields.Resolve(row, path) ?? throw new JsonLogicException($"Field '{path}' is not queryable.");
            }

            if (JsonLogicEvaluator.TryGetOperation(node, out var operation, out var operands) && operation is "ago" or "fromNow")
            {
                return Relative(operation, operands, targetType);
            }

            if (node is JsonObject or JsonArray)
            {
                throw new JsonLogicException($"'{node.ToJsonString()}' cannot be used as a query operand.");
            }

            var type = targetType ?? InferLiteralType(node);
            return Expression.Constant(ConvertLiteral(node, type), type);
        }

        /// <summary><c>{"ago": [3, "days"]}</c> or <c>{"fromNow": [3, "days"]}</c> as a constant of the date field's type.</summary>
        private MemberExpression Relative(string operation, IReadOnlyList<JsonNode?> args, Type? targetType)
        {
            var target = targetType is null ? null : Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (target != typeof(DateTimeOffset) && target != typeof(DateTime))
            {
                throw new JsonLogicException($"'{operation}' can only be compared with a date field.");
            }

            if (now is not { } current)
            {
                throw new JsonLogicException($"'{operation}' isn't available here.");
            }

            if (args.Count != 2 || args[0] is not JsonValue amountValue || !amountValue.TryGetValue<int>(out var amount) || amount < 0
                || args[1] is not JsonValue unitValue || !unitValue.TryGetValue<string>(out var unit))
            {
                throw new JsonLogicException($"'{operation}' takes a whole number and a unit, e.g. {{\"{operation}\": [3, \"days\"]}}.");
            }

            // Checked in whole units before building the TimeSpan, which would overflow on huge amounts.
            var minutesPerUnit = unit switch
            {
                "minutes" => 1L,
                "hours" => 60L,
                "days" => 1440L,
                "weeks" => 10080L,
                _ => throw new JsonLogicException($"'{operation}' units are minutes, hours, days or weeks, not '{unit}'."),
            };
            if (amount * minutesPerUnit > MaxRelativeDays * 1440L)
            {
                throw new JsonLogicException($"'{operation}' can reach at most {MaxRelativeDays} days.");
            }

            var span = TimeSpan.FromMinutes(amount * minutesPerUnit);
            var moment = operation == "ago" ? current - span : current + span;
            // A field of a captured object, not a constant, so EF sends it as a parameter and reuses the compiled query.
            return target == typeof(DateTime)
                ? Expression.Field(Expression.Constant(new Captured<DateTime>(moment.UtcDateTime)), nameof(Captured<DateTime>.Value))
                : Expression.Field(Expression.Constant(new Captured<DateTimeOffset>(moment.ToUniversalTime())), nameof(Captured<DateTimeOffset>.Value));
        }

        private static (Expression Left, Expression Right) Unify(Expression left, Expression right)
        {
            if (left.Type == right.Type)
            {
                return (left, right);
            }

            // Lift to Nullable<T> when one side is T? and the other T.
            var lu = Nullable.GetUnderlyingType(left.Type);
            var ru = Nullable.GetUnderlyingType(right.Type);
            if (lu == right.Type)
            {
                return (left, Expression.Convert(right, left.Type));
            }

            if (ru == left.Type)
            {
                return (Expression.Convert(left, right.Type), right);
            }

            throw new JsonLogicException($"Cannot compare {left.Type.Name} with {right.Type.Name}.");
        }

        private static Expression AsBoolean(Expression field) =>
            field.Type == typeof(bool) ? field
            : field.Type == typeof(bool?) ? Expression.Equal(field, Expression.Constant(true, typeof(bool?)))
            : throw new JsonLogicException($"Field of type {field.Type.Name} is not a boolean condition.");

        private static bool IsVar(JsonNode? node) =>
            JsonLogicEvaluator.TryGetOperation(node, out var name, out _) && name == "var";

        private static JsonNode? Single(string name, IReadOnlyList<JsonNode?> args) =>
            args.Count == 1 ? args[0] : throw new JsonLogicException($"Operator '{name}' takes one operand.");

        private static Type InferLiteralType(JsonNode? node) => JsonSemantics.KindOf(node) switch
        {
            JsonValueKind.String => typeof(string),
            JsonValueKind.Number => typeof(double),
            JsonValueKind.True or JsonValueKind.False => typeof(bool),
            _ => typeof(object),
        };
    }

    /// <summary>A value sent as a query parameter, so EF reuses one compiled query for every value.</summary>
    internal static Expression Parameterized<TValue>(TValue value) =>
        Expression.Field(Expression.Constant(new Captured<TValue>(value)), nameof(Captured<TValue>.Value));

    /// <summary>Holds a value the way a lambda closure would, which query providers parameterize.</summary>
    private sealed class Captured<TValue>(TValue value)
    {
        public readonly TValue Value = value;
    }

    internal static object? ConvertLiteral(JsonNode? node, Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (node is null)
        {
            return !type.IsValueType || underlying is not null
                ? null
                : throw new JsonLogicException($"null cannot be compared with non-nullable {type.Name}.");
        }

        var target = underlying ?? type;
        try
        {
            if (target.IsEnum)
            {
                return JsonSemantics.KindOf(node) == JsonValueKind.String
                    ? Enum.Parse(target, node.GetValue<string>(), ignoreCase: true)
                    : Enum.ToObject(target, node.Deserialize<long>());
            }

            if (target == typeof(Guid))
            {
                return Guid.Parse(node.GetValue<string>());
            }

            if (target == typeof(DateTimeOffset))
            {
                return DateTimeOffset.Parse(node.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            }

            if (target == typeof(DateTime))
            {
                return DateTime.Parse(node.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            }

            if (target == typeof(string))
            {
                if (JsonSemantics.KindOf(node) != JsonValueKind.String)
                {
                    throw new JsonLogicException($"Expected a string literal but got {node.ToJsonString()}.");
                }

                // Postgres can't hold NUL in text, so nothing could match and the query would fail.
                var text = node.GetValue<string>();
                return text.Contains('\0', StringComparison.Ordinal) ? throw new JsonLogicException("Text can't contain NUL characters.") : text;
            }

            return node.Deserialize(target);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or ArgumentException or OverflowException)
        {
            throw new JsonLogicException($"Literal {node.ToJsonString()} cannot be converted to {target.Name}.", ex);
        }
    }
}
