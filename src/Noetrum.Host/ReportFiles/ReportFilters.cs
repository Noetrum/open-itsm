using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Noetrum.Host.ConfigurationPackages;

namespace Noetrum.Host.ReportFiles;

/// <summary>Reads the JSON Logic a report keeps as text.</summary>
internal static partial class ReportFilters
{
    // Without this, a repeated property only fails once the object is read.
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>The filter as JSON, or null when it isn't any: then it's left for the report's own checks to refuse.</summary>
    public static JsonNode? Parse(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(filter, documentOptions: Strict);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool AreSame(string? a, string? b) =>
        string.Equals(a, b, StringComparison.Ordinal) || (Parse(a) is { } left && Parse(b) is { } right && JsonNode.DeepEquals(left, right));

    /// <summary>Whether it names someone by email address. Written out again first, so escapes can't hide it.</summary>
    public static bool NamesPeople(JsonNode filter) => filter.ToJsonString().Contains($"\"{PackageReferences.PersonPrefix}", StringComparison.Ordinal);

    public static bool HasIds(JsonNode filter) => Id().IsMatch(filter.ToJsonString());

    [GeneratedRegex("\"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\"", RegexOptions.CultureInvariant)]
    private static partial Regex Id();
}
