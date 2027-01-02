using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Metadata.Application.MetadataChecks;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// The texts of a field in one language. What's left out is shown as it's written on the field itself, whatever language that is in.
/// </summary>
/// <param name="Options">For a choice field with its own options: option to what is shown for it.</param>
public sealed record FieldTranslation(string? Label = null, string? Description = null, IReadOnlyDictionary<string, string>? Options = null);

/// <summary>
/// Checks and stores the translations administrators write, by language. Blank texts are dropped, so "no translation" is always
/// stored the same way: as nothing. In requests, leaving translations out keeps the stored ones and an empty object removes them,
/// so a client that doesn't know about them can't lose them.
/// </summary>
internal static class Translations
{
    private const string UnknownLanguage = "Translations can be in en, es, de or fr.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static IEnumerable<(string Field, string Message)?> Check(IReadOnlyDictionary<string, FieldTranslation>? translations, IReadOnlyList<string>? options)
    {
        foreach (var (language, texts) in translations ?? new Dictionary<string, FieldTranslation>())
        {
            var path = $"translations.{language}";
            yield return Disallowed(!AppLanguages.IsKnown(language), "translations", UnknownLanguage);
            yield return ValidateText(texts?.Label, $"{path}.label", 100, required: false);
            yield return ValidateText(texts?.Description, $"{path}.description", 1000, required: false);
            foreach (var (option, text) in texts?.Options ?? new Dictionary<string, string>())
            {
                yield return Disallowed(options?.Contains(option, StringComparer.Ordinal) != true, $"{path}.options", $"'{option}' isn't one of the field's options.");
                yield return ValidateText(text, $"{path}.options", MetadataService.MaxOptionLength, required: false);
            }
        }
    }

    public static IEnumerable<(string Field, string Message)?> Check(IReadOnlyDictionary<string, string>? translations, string path)
    {
        foreach (var (language, text) in translations ?? new Dictionary<string, string>())
        {
            yield return Disallowed(!AppLanguages.IsKnown(language), $"{path}.translations", UnknownLanguage);
            yield return ValidateText(text, $"{path}.translations", ValueListService.MaxLabelLength, required: false);
        }
    }

    public static JsonObject? ToStored(IReadOnlyDictionary<string, FieldTranslation>? translations)
    {
        var stored = new JsonObject();
        foreach (var (language, texts) in translations ?? new Dictionary<string, FieldTranslation>())
        {
            var options = Filled(texts?.Options);
            var kept = new FieldTranslation(Filled(texts?.Label), Filled(texts?.Description), options.Count == 0 ? null : options);
            if (kept != new FieldTranslation())
            {
                stored[language] = JsonSerializer.SerializeToNode(kept, Json);
            }
        }

        return stored.Count == 0 ? null : stored;
    }

    public static JsonObject? ToStored(IReadOnlyDictionary<string, string>? translations)
    {
        var filled = Filled(translations);
        return filled.Count == 0 ? null : JsonSerializer.SerializeToNode(filled, Json)!.AsObject();
    }

    public static IReadOnlyDictionary<string, FieldTranslation>? OfField(JsonObject? stored) => stored?.Deserialize<Dictionary<string, FieldTranslation>>(Json);

    public static IReadOnlyDictionary<string, string>? OfValue(JsonObject? stored) => stored?.Deserialize<Dictionary<string, string>>(Json);

    /// <summary>What one of a field's own options is called, by language.</summary>
    public static IReadOnlyDictionary<string, string>? OfOption(IReadOnlyDictionary<string, FieldTranslation>? field, string option)
    {
        var texts = (field ?? new Dictionary<string, FieldTranslation>())
            .Where(t => t.Value.Options?.ContainsKey(option) == true)
            .ToDictionary(t => t.Key, t => t.Value.Options![option], StringComparer.Ordinal);
        return texts.Count == 0 ? null : texts;
    }

    private static string? Filled(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static Dictionary<string, string> Filled(IReadOnlyDictionary<string, string>? texts) =>
        (texts ?? new Dictionary<string, string>())
            .Where(t => Filled(t.Value) is not null)
            .ToDictionary(t => t.Key, t => t.Value.Trim(), StringComparer.Ordinal);
}
