using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Noetrum.Expressions.Queries;

/// <summary>
/// Tests on one key of a JSON document, written as SQL/JSON paths. Values are passed as path variables; the key and
/// <c>like_regex</c> patterns can't be, so keys are limited to <see cref="IsKey"/> and patterns are JSON string literals.
/// </summary>
/// <remarks>
/// The variables also name the test (<c>key</c>, <c>op</c> and the value <c>v</c>), for databases that can't run paths with
/// filters: SQL Server's <c>json_matches</c> function answers from them alone. Keep the two in step.
/// <para>Paths are lax: a comparison with a list matches when any of its items does, and a missing key matches nothing.</para>
/// </remarks>
internal sealed class JsonDocumentAccess<T>(Expression<Func<T, string, string, bool>> matches, Expression<Func<T, string, DateTimeOffset?>> time)
{
    /// <summary>The key holds something other than null or an empty list.</summary>
    public Expression HasValue(ParameterExpression row, string key) => Matches(row, $"$ ? (@.\"{key}\" != null)", Variables(key, "has"));

    /// <param name="op">A SQL/JSON path comparison operator.</param>
    /// <param name="value">A string, number or boolean.</param>
    public Expression Compare(ParameterExpression row, string key, string op, JsonNode value) =>
        Matches(row, $"$ ? (@.\"{key}\" {op} $v)", Variables(key, op, value));

    public Expression EqualsAny(ParameterExpression row, string key, JsonArray values) =>
        Matches(row, $"$ ? (@.\"{key}\" == $v[*])", Variables(key, "any", values));

    public Expression ListContains(ParameterExpression row, string key, JsonNode value) =>
        Matches(row, $"$ ? (@.\"{key}\".type() == \"array\" && @.\"{key}\"[*] == $v)", Variables(key, "item", value));

    public Expression TextContains(ParameterExpression row, string key, string text, bool ignoreCase) =>
        // The q flag takes the pattern literally, so nothing in the text acts as a regular expression.
        Matches(row, $"$ ? (@.\"{key}\".type() == \"string\" && @.\"{key}\" like_regex {JsonSerializer.Serialize(text)} flag \"{(ignoreCase ? "iq" : "q")}\")", Variables(key, ignoreCase ? "itext" : "text", JsonValue.Create(text)));

    public Expression Time(ParameterExpression row, string key) => Bind(time, row, Parameter(key));

    private static string Variables(string key, string op, JsonNode? value = null) =>
        new JsonObject { ["key"] = key, ["op"] = op, ["v"] = value?.DeepClone() }.ToJsonString();

    private Expression Matches(ParameterExpression row, string path, string variables) => Bind(matches, row, Parameter(path), Parameter(variables));

    private static Expression Parameter(string value) => JsonLogicQueryTranslator.Parameterized(value);

    private static Expression Bind(LambdaExpression lambda, params Expression[] arguments) =>
        lambda.Parameters.Zip(arguments).Aggregate(lambda.Body, (body, pair) => new ParameterReplacer(pair.First, pair.Second).Visit(body));
}

internal static partial class JsonDocumentAccess
{
    /// <summary>Field keys as administrators may define them; nothing that needs escaping in a path.</summary>
    public static bool IsKey(string key) => Key().IsMatch(key);

    /// <summary>A date and time with an offset, which is compared as a moment rather than as text.</summary>
    public static bool IsTime(string value) => TimeWithOffset().IsMatch(value);

    [GeneratedRegex(@"\A[a-z][a-z0-9_]{0,62}\z")]
    private static partial Regex Key();

    [GeneratedRegex(@"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimeWithOffset();
}
