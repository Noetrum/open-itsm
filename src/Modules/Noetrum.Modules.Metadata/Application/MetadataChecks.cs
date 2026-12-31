using System.Text.RegularExpressions;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Input checks shared by the metadata services. Each returns <c>null</c> when the input is fine.</summary>
internal static partial class MetadataChecks
{
    public static (string Field, string Message)? ValidateKey(string? key, string field) =>
        key is not null && KeyPattern().IsMatch(key)
            ? null
            : (field, "Keys must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.");

    /// <summary>Value keys are stored on records, so they are restricted to stable, URL- and JSON-safe characters.</summary>
    public static (string Field, string Message)? ValidateValueKey(string? key, string field) =>
        key is not null && ValueKeyPattern().IsMatch(key)
            ? null
            : (field, "Value keys must be 1-63 characters: lowercase letters, digits, underscores and hyphens, starting with a letter or digit.");

    public static (string Field, string Message)? ValidateText(string? value, string field, int maxLength, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? (field, $"{field} is required.") : null;
        }

        return value.Length > maxLength ? (field, $"{field} must be at most {maxLength} characters.") : null;
    }

    public static (string Field, string Message)? Disallowed(bool present, string field, string message) => present ? (field, message) : null;

    public static MetadataError? Invalid(params (string Field, string Message)?[] checks)
    {
        var errors = checks
            .Where(c => c is not null)
            .GroupBy(c => c!.Value.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(c => c!.Value.Message).ToArray(), StringComparer.Ordinal);

        return errors.Count == 0 ? null : new MetadataError(MetadataErrorKind.Validation, errors);
    }

    /// <summary>Checks an If-Match header against the stored version: 428 when it's missing, 412 when it's stale or malformed.</summary>
    public static MetadataError? CheckIfMatch(string? ifMatch, ulong version)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return MetadataError.PreconditionRequired;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == version ? null : MetadataError.PreconditionFailed;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,62}$")]
    private static partial Regex ValueKeyPattern();
}
