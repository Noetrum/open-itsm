using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Checks a catalog item's questions when it's saved, and the answers when it's requested. The web form applies the
/// same rules as people type, but only this decides.
/// </summary>
internal static partial class CatalogForm
{
    private const string Yes = "true";
    private const string No = "false";

    /// <summary>Largest whole number accepted: what JavaScript clients can represent exactly.</summary>
    private const long MaxNumber = 9_007_199_254_740_991;

    /// <summary>Whether text holds characters that can't be shown or stored; line breaks and tabs are fine in long text.</summary>
    public static bool HasControlCharacters(string text, bool multiline) => text.Any(c => char.IsControl(c) && !(multiline && c is ('\n' or '\r' or '\t')));

    private static bool HasOptions(CatalogQuestionType type) => type is CatalogQuestionType.Choice or CatalogQuestionType.MultiChoice;

    /// <summary>Problems with the questions, by path. Whether named value lists exist is checked by the caller.</summary>
    public static void CheckQuestions(IReadOnlyList<CatalogQuestion?> questions, Dictionary<string, string[]> errors)
    {
        if (questions.Count > CatalogItem.MaxQuestions)
        {
            errors["questions"] = [$"At most {CatalogItem.MaxQuestions} questions."];
            return;
        }

        var earlier = new Dictionary<string, CatalogQuestion>(StringComparer.Ordinal);
        for (var i = 0; i < questions.Count; i++)
        {
            if (QuestionProblem(questions[i], earlier) is { } problem)
            {
                errors[$"questions[{i}]"] = [problem];
            }

            if (questions[i] is { Key: { } key } question)
            {
                earlier.TryAdd(key, question);
            }
        }
    }

    private static string? QuestionProblem(CatalogQuestion? q, Dictionary<string, CatalogQuestion> earlier)
    {
        if (q is null)
        {
            return "A question is required.";
        }

        if (q.Key is null || !KeyPattern().IsMatch(q.Key))
        {
            return "The question key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.";
        }

        if (earlier.ContainsKey(q.Key))
        {
            return $"Another question already has the key '{q.Key}'.";
        }

        if (string.IsNullOrWhiteSpace(q.Label) || q.Label.Trim().Length > CatalogQuestion.LabelMaxLength)
        {
            return $"The question needs a label of at most {CatalogQuestion.LabelMaxLength} characters.";
        }

        if (q.Help is { Length: > CatalogQuestion.HelpMaxLength })
        {
            return $"The help text can be at most {CatalogQuestion.HelpMaxLength} characters.";
        }

        if (HasControlCharacters(q.Label, multiline: false) || HasControlCharacters(q.Help ?? string.Empty, multiline: false))
        {
            return "The label and help text must each be on one line, without control characters.";
        }

        if (!Enum.IsDefined(q.Type))
        {
            return $"Type must be one of {string.Join(", ", Enum.GetNames<CatalogQuestionType>())}.";
        }

        if (HasOptions(q.Type) && OptionsProblem(q) is { } options)
        {
            return options;
        }

        return q.ShowWhen is { } showWhen ? ShowWhenProblem(showWhen, earlier) : null;
    }

    private static string? OptionsProblem(CatalogQuestion q)
    {
        var options = q.Options ?? [];
        if (q.ListKey is not null)
        {
            return options.Count > 0 ? "Give options or a value list, not both." : null;
        }

        if (options.Count is 0 or > CatalogQuestion.MaxOptions)
        {
            return $"Give 1 to {CatalogQuestion.MaxOptions} options, or a value list.";
        }

        if (options.Any(o => string.IsNullOrWhiteSpace(o) || o.Trim().Length > CatalogQuestion.OptionMaxLength || HasControlCharacters(o, multiline: false)))
        {
            return $"Each option needs text of at most {CatalogQuestion.OptionMaxLength} characters, on one line.";
        }

        return options.Select(o => o.Trim()).Distinct(StringComparer.Ordinal).Count() != options.Count ? "Each option may appear once." : null;
    }

    private static string? ShowWhenProblem(CatalogShowWhen showWhen, Dictionary<string, CatalogQuestion> earlier)
    {
        if (showWhen.Question is null || !earlier.TryGetValue(showWhen.Question, out var on))
        {
            return "Show-when must name a question above this one.";
        }

        if (on.Type != CatalogQuestionType.YesNo && !HasOptions(on.Type))
        {
            return "Show-when can only depend on a yes/no or choice question.";
        }

        var values = showWhen.AnyOf ?? [];
        if (values.Count is 0 or > CatalogQuestion.MaxOptions || values.Any(v => string.IsNullOrWhiteSpace(v) || HasControlCharacters(v, multiline: false)))
        {
            return "Show-when needs at least one answer that shows the question.";
        }

        // Values from a value list aren't checked: the list can change on its own.
        IEnumerable<string> known = on.Type == CatalogQuestionType.YesNo ? [Yes, No] : on.ListKey is null ? (on.Options ?? []).Select(o => o?.Trim() ?? string.Empty) : values;
        return values.Except(known, StringComparer.Ordinal).FirstOrDefault() is { } unknown
            ? $"Show-when names '{unknown}', which isn't an answer to '{on.Label}'."
            : null;
    }

    /// <summary>Trims text and keeps only what each question's type uses.</summary>
    public static CatalogQuestion Normalize(CatalogQuestion q) => q with
    {
        Label = q.Label.Trim(),
        Help = string.IsNullOrWhiteSpace(q.Help) ? null : q.Help.Trim(),
        Options = HasOptions(q.Type) && q.ListKey is null ? [.. q.Options!.Select(o => o.Trim())] : null,
        ListKey = HasOptions(q.Type) ? q.ListKey : null,
    };

    /// <summary>
    /// Reads the answers in question order. Questions hidden by an earlier answer are skipped and their answers
    /// dropped. People's ids are left in <see cref="CatalogAnswer.Text"/> for the caller to resolve.
    /// </summary>
    public static List<CatalogAnswer> Read(IReadOnlyList<CatalogOfferQuestionDto> questions, JsonObject answers, Dictionary<string, List<string>> errors)
    {
        var read = new List<CatalogAnswer>();
        foreach (var unknown in answers.Select(a => a.Key).Except(questions.Select(q => q.Key), StringComparer.Ordinal))
        {
            errors[Path(unknown)] = ["This item doesn't ask that. It may have changed: reload the form."];
        }

        foreach (var question in questions)
        {
            if (!IsShown(question, read))
            {
                continue;
            }

            var value = answers[question.Key];
            if (IsBlank(value))
            {
                if (question.Required)
                {
                    errors[Path(question.Key)] = [$"{question.Label} is required."];
                }

                continue;
            }

            var (answer, problem) = ReadOne(question, value!);
            if (answer is null)
            {
                errors[Path(question.Key)] = [problem!];
                continue;
            }

            read.Add(answer);
        }

        return read;
    }

    public static string Path(string questionKey) => $"answers.{questionKey}";

    private static bool IsShown(CatalogOfferQuestionDto question, List<CatalogAnswer> read)
    {
        if (question.ShowWhen is not { } showWhen)
        {
            return true;
        }

        return read.FirstOrDefault(a => a.Key == showWhen.Question)?.Value switch
        {
            null => false,
            JsonArray many => many.Any(v => showWhen.AnyOf.Contains(v!.GetValue<string>(), StringComparer.Ordinal)),
            var one when one.GetValueKind() is JsonValueKind.True or JsonValueKind.False => showWhen.AnyOf.Contains(one.GetValue<bool>() ? Yes : No, StringComparer.Ordinal),
            var one => showWhen.AnyOf.Contains(one.GetValue<string>(), StringComparer.Ordinal),
        };
    }

    private static bool IsBlank(JsonNode? value) => value switch
    {
        null => true,
        JsonArray { Count: 0 } => true,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => string.IsNullOrWhiteSpace(v.GetValue<string>()),
        _ => false,
    };

    private static (CatalogAnswer? Answer, string? Problem) ReadOne(CatalogOfferQuestionDto q, JsonNode value)
    {
        CatalogAnswer Answer(JsonNode stored, string text) => new(q.Key, q.Label, q.Type, stored, text);
        var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>().Trim() : null;
        switch (q.Type)
        {
            case CatalogQuestionType.Text or CatalogQuestionType.LongText or CatalogQuestionType.Person:
                var max = q.Type == CatalogQuestionType.LongText ? CatalogQuestion.LongTextMaxLength : CatalogQuestion.TextMaxLength;
                if (text is null || text.Length > max || HasControlCharacters(text, multiline: q.Type == CatalogQuestionType.LongText))
                {
                    return (null, $"{q.Label} must be text of at most {max} characters{(q.Type == CatalogQuestionType.LongText ? "" : " on one line")}.");
                }

                return (Answer(text, text), null);

            case CatalogQuestionType.WholeNumber:
                return value is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.TryGetValue<long>(out var whole) && whole is >= -MaxNumber and <= MaxNumber
                    ? (Answer(whole, whole.ToString(CultureInfo.InvariantCulture)), null)
                    : (null, $"{q.Label} must be a whole number.");

            case CatalogQuestionType.YesNo:
                return value.GetValueKind() is JsonValueKind.True or JsonValueKind.False
                    ? (Answer(value.GetValue<bool>(), value.GetValue<bool>() ? "Yes" : "No"), null)
                    : (null, $"{q.Label} must be yes or no (true or false).");

            case CatalogQuestionType.Date:
                return text is not null && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? (Answer(text, text), null)
                    : (null, $"{q.Label} must be a date (yyyy-MM-dd).");

            case CatalogQuestionType.Choice:
                return q.Options.FirstOrDefault(o => o.Value == text) is { } chosen
                    ? (Answer(chosen.Value, chosen.Label), null)
                    : (null, $"{q.Label} must be one of the options.");

            case CatalogQuestionType.MultiChoice:
                var wanted = value is JsonArray list && list.All(v => v?.GetValueKind() == JsonValueKind.String)
                    ? list.Select(v => v!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                    : null;
                var options = q.Options.Where(o => wanted?.Contains(o.Value) == true).ToList();
                return wanted is not null && options.Count == wanted.Count
                    ? (Answer(new JsonArray([.. options.Select(o => (JsonNode)o.Value)]), string.Join(", ", options.Select(o => o.Label))), null)
                    : (null, $"{q.Label} must be a list of the options.");

            default:
                return (null, $"{q.Label} has a type this version doesn't support.");
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();
}
