using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Queries;

/// <summary>Reads a list's JSON Logic <c>filter</c> parameter: text from outside, limited to the fields a list maps.</summary>
public static class JsonLogicFilter
{
    public const int MaxLength = 4096;

    /// <summary>Without this, a repeated property is only found when the object is first used, as an <see cref="ArgumentException"/>.</summary>
    private static readonly JsonDocumentOptions NoDuplicates = new() { AllowDuplicateProperties = false };

    /// <param name="now">What relative times (<c>ago</c>, <c>fromNow</c>) are relative to.</param>
    public static bool TryParse<T>(string filter, DateTimeOffset now, FieldMap<T> fields, out Expression<Func<T, bool>>? predicate, out string? error)
    {
        ArgumentNullException.ThrowIfNull(filter);
        predicate = null;
        if (filter.Length > MaxLength)
        {
            error = $"Filter must be at most {MaxLength} characters.";
            return false;
        }

        JsonNode? rule;
        try
        {
            rule = JsonNode.Parse(filter, documentOptions: NoDuplicates);
        }
        catch (JsonException)
        {
            error = "Filter must be a JSON Logic expression.";
            return false;
        }

        try
        {
            predicate = JsonLogicQueryTranslator.ToPredicate(rule, fields, now);
            error = null;
            return true;
        }
        catch (JsonLogicException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
