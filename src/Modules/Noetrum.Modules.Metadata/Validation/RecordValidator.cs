using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Validation;

/// <summary>
/// Validates a record's extension data and business rules against its resolved type. Rule
/// conditions see the whole record (core fields at the root, extension fields under <c>ext</c>)
/// and, on update, the prior state for <c>changed</c>/<c>previous</c>.
/// </summary>
public sealed partial class RecordValidator(JsonLogicEvaluator evaluator, ILogger<RecordValidator> logger)
{
    public const int DefaultTextMaxLength = 500;
    public const int DefaultLongTextMaxLength = 100_000;

    /// <summary>The longest text a text field accepts, given its own limit if it has one.</summary>
    public static int MaxLengthOf(FieldType type, int? maxLength) => maxLength ?? (type == FieldType.Text ? DefaultTextMaxLength : DefaultLongTextMaxLength);

    public IReadOnlyList<FieldError> Validate(ResolvedType type, JsonObject record, JsonObject? previous = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(record);

        var errors = new List<FieldError>();
        var context = new EvaluationContext(record, previous);

        if (type.Type.IsAbstract)
        {
            errors.Add(new FieldError(string.Empty, "abstract_type", $"'{type.Type.Name}' is abstract; choose a concrete type."));
        }

        JsonObject ext;
        switch (record["ext"])
        {
            case null:
                ext = [];
                break;
            case JsonObject obj:
                ext = obj;
                break;
            default:
                errors.Add(new FieldError("ext", "invalid_type", "Extension data must be an object."));
                return errors;
        }

        var known = type.Fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
        foreach (var (key, _) in ext)
        {
            if (!known.ContainsKey(key))
            {
                errors.Add(new FieldError($"ext.{key}", "unknown_field", $"'{key}' is not a field of '{type.Type.Name}'."));
            }
        }

        var previousExt = previous?["ext"] as JsonObject;
        foreach (var field in type.Fields)
        {
            ValidateField(type, field, ext[field.Key], previousExt?[field.Key], context, errors);
        }

        ValidateCoreFields(type, record, previous, errors);

        foreach (var rule in type.Rules.Where(r => r.Kind == RuleKind.Validation))
        {
            var path = rule.FieldKey is null ? string.Empty : $"ext.{rule.FieldKey}";
            // Validation rules always have a condition; a missing one fails closed.
            if (rule.Condition is null || !Passes(rule.Condition, context, rule.RuleKey, valueOnError: false))
            {
                errors.Add(new FieldError(path, "rule", rule.Message ?? $"Rule '{rule.RuleKey}' failed.", rule.RuleKey));
            }
        }

        return errors;
    }

    /// <summary>
    /// The built-in ITIL fields at the record root. A value for a field the type's core type doesn't have is refused
    /// (severity on a service request); the owning module checks that people exist.
    /// </summary>
    private static void ValidateCoreFields(ResolvedType type, JsonObject record, JsonObject? previous, List<FieldError> errors)
    {
        foreach (var path in CoreTypeFields.AllPaths)
        {
            if (!IsEmpty(record[path]) && !CoreTypeFields.TryGet(type.CoreTypeKey, path, out _))
            {
                errors.Add(new FieldError(path, "unknown_field", $"'{path}' is not a field of '{type.Type.Name}'."));
            }
        }

        foreach (var field in type.CoreFields)
        {
            if (IsEmpty(record[field.Path]))
            {
                continue;
            }

            if (CheckCoreField(type, field, record, previous) is { } problem)
            {
                errors.Add(new FieldError(field.Path, "invalid_type", $"{field.Label} {problem}."));
            }
        }
    }

    private static string? CheckCoreField(ResolvedType type, CoreTypeField field, JsonObject record, JsonObject? previous)
    {
        var value = record[field.Path]!;
        switch (field.Kind)
        {
            case CoreFieldKind.Choice:
                if (value.GetValueKind() != JsonValueKind.String)
                {
                    return "must be one of the allowed options";
                }

                var key = value.GetValue<string>();
                var choice = type.ChoicesFor(field).FirstOrDefault(c => c.Key == key);
                var unchanged = previous?[field.Path] is JsonValue old && old.GetValueKind() == JsonValueKind.String && old.GetValue<string>() == key;
                if (choice is null || (!choice.IsActive && !unchanged))
                {
                    return "must be one of the allowed options";
                }

                // A dependent value (subcategory) must sit under the parent field's current value.
                if (field.ParentPath is { } parentPath && choice.ParentKey is { } parentKey
                    && (record[parentPath] is not JsonValue parent || parent.GetValueKind() != JsonValueKind.String || parent.GetValue<string>() != parentKey))
                {
                    return $"must belong to the chosen {CoreTypeFields.For(type.CoreTypeKey).First(f => f.Path == parentPath).Label.ToLowerInvariant()}";
                }

                return null;
            case CoreFieldKind.Level:
                return value.GetValueKind() == JsonValueKind.Number && value.AsValue().TryGetValue<int>(out var level) && field.Levels!.Any(l => l.Value == level)
                    ? null
                    : $"must be one of {string.Join(", ", field.Levels!.Select(l => l.Value))}";
            case CoreFieldKind.Boolean:
                return value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? null : "must be true or false";
            case CoreFieldKind.LongText:
                return value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Length <= (field.MaxLength ?? DefaultLongTextMaxLength)
                    ? null
                    : $"must be text of at most {field.MaxLength ?? DefaultLongTextMaxLength} characters";
            case CoreFieldKind.Person:
                return value.GetValueKind() == JsonValueKind.String && Guid.TryParse(value.GetValue<string>(), out _) ? null : "must be a person id";
            case CoreFieldKind.DateTime:
                if (TryReadDateTime(value) is not { } at)
                {
                    return "must be an ISO 8601 date and time with an offset";
                }

                // Only compared when the other value is valid too; if it isn't, its own error says so.
                return field.NotBeforePath is { } otherPath && TryReadDateTime(record[otherPath]) is { } other && at < other
                    ? $"can't be before {CoreTypeFields.For(type.CoreTypeKey).First(f => f.Path == otherPath).Label.ToLowerInvariant()}"
                    : null;
            default:
                return "has an unsupported type";
        }
    }

    private static DateTimeOffset? TryReadDateTime(JsonNode? value) =>
        value is JsonValue v && v.GetValueKind() == JsonValueKind.String
        && IsoDateTimeWithOffset().IsMatch(v.GetValue<string>())
        && DateTimeOffset.TryParse(v.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at
            : null;

    private void ValidateField(ResolvedType type, FieldDefinition field, JsonNode? value, JsonNode? previousValue, EvaluationContext context, List<FieldError> errors)
    {
        var path = $"ext.{field.Key}";

        if (IsEmpty(value))
        {
            if (IsRequired(field, context))
            {
                errors.Add(new FieldError(path, "required", $"{field.Label} is required."));
            }

            return;
        }

        var problem = field.FieldType is FieldType.Choice or FieldType.MultiChoice
            ? CheckChoice(field, type.ChoicesFor(field), value!, previousValue)
            : CheckType(field, value!);
        if (problem is not null)
        {
            errors.Add(new FieldError(path, "invalid_type", $"{field.Label} {problem}."));
        }
    }

    /// <summary>
    /// A choice must be one of the field's values. A deactivated value is only accepted if the record
    /// already had it, so existing records stay valid but new selections can't use retired values.
    /// </summary>
    private static string? CheckChoice(FieldDefinition field, IReadOnlyList<ListValue> choices, JsonNode value, JsonNode? previousValue)
    {
        var byKey = choices.ToDictionary(c => c.Key, StringComparer.Ordinal);
        var kept = previousValue switch
        {
            JsonArray previousItems => previousItems.Select(i => i?.GetValueKind() == JsonValueKind.String ? i.GetValue<string>() : null).OfType<string>().ToHashSet(StringComparer.Ordinal),
            JsonValue single when single.GetValueKind() == JsonValueKind.String => [single.GetValue<string>()],
            _ => [],
        };

        bool Allowed(string? key) => key is not null && byKey.TryGetValue(key, out var choice) && (choice.IsActive || kept.Contains(key));

        if (field.FieldType == FieldType.Choice)
        {
            return value.GetValueKind() == JsonValueKind.String && Allowed(value.GetValue<string>()) ? null : "must be one of the allowed options";
        }

        if (value is not JsonArray items)
        {
            return "must be a list of options";
        }

        var selected = items.Select(i => i?.GetValueKind() == JsonValueKind.String ? i.GetValue<string>() : null).ToList();
        return selected.All(Allowed) && selected.Distinct(StringComparer.Ordinal).Count() == selected.Count
            ? null
            : "must contain distinct allowed options";
    }

    /// <summary>Whether the field must have a value: statically, or because its required-when holds (or can't be evaluated).</summary>
    public bool IsRequired(FieldDefinition field, EvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.IsRequired
            || (field.RequiredWhen is not null && Passes(field.RequiredWhen, context, $"{field.Key}.requiredWhen", valueOnError: true));
    }

    private static string? CheckType(FieldDefinition field, JsonNode value)
    {
        var kind = value.GetValueKind();
        switch (field.FieldType)
        {
            case FieldType.Text:
            case FieldType.LongText:
                if (kind != JsonValueKind.String)
                {
                    return "must be text";
                }

                var max = MaxLengthOf(field.FieldType, field.MaxLength);
                return value.GetValue<string>().Length > max ? $"must be at most {max} characters" : null;

            case FieldType.WholeNumber:
                if (kind != JsonValueKind.Number)
                {
                    return "must be a whole number";
                }

                var number = JsonSemantics.ToNumber(value);
                return Math.Floor(number) == number && Math.Abs(number) <= 9_007_199_254_740_991 ? null : "must be a whole number";

            case FieldType.Number:
                return kind == JsonValueKind.Number ? null : "must be a number";

            case FieldType.Boolean:
                return kind is JsonValueKind.True or JsonValueKind.False ? null : "must be true or false";

            case FieldType.Date:
                return kind == JsonValueKind.String
                    && DateOnly.TryParseExact(value.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null
                    : "must be a date (YYYY-MM-DD)";

            case FieldType.DateTime:
                return kind == JsonValueKind.String
                    && IsoDateTimeWithOffset().IsMatch(value.GetValue<string>())
                    && DateTimeOffset.TryParse(value.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null
                    : "must be an ISO 8601 date-time with a time zone offset";

            case FieldType.Person:
            case FieldType.Group:
            case FieldType.Reference:
                return kind == JsonValueKind.String && Guid.TryParse(value.GetValue<string>(), out _) ? null : "must be an identifier";

            default:
                return "has an unsupported type";
        }
    }

    /// <summary>
    /// Evaluates a condition. On an evaluation error the caller's fail-closed value is used:
    /// a validation rule counts as failed, a required-when counts as required.
    /// </summary>
    private bool Passes(JsonObject condition, EvaluationContext context, string source, bool valueOnError)
    {
        try
        {
            return evaluator.IsTruthy(condition, context);
        }
        catch (JsonLogicException ex)
        {
            LogConditionFailed(logger, ex, source);
            return valueOnError;
        }
    }

    /// <summary>Missing, null, an empty string or an empty list.</summary>
    public static bool IsEmpty(JsonNode? value) =>
        value is null
        || (value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Length == 0)
        || (value is JsonArray array && array.Count == 0);

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex IsoDateTimeWithOffset();

    [LoggerMessage(EventId = 3000, Level = LogLevel.Error, Message = "Condition {Source} failed to evaluate; treating it as failed")]
    private static partial void LogConditionFailed(ILogger logger, Exception exception, string source);
}
