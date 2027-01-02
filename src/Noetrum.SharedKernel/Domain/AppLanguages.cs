namespace Noetrum.SharedKernel.Domain;

/// <summary>The languages people can use the product in, as in <c>web/src/i18n/languages.ts</c>.</summary>
public static class AppLanguages
{
    public static IReadOnlyList<string> All { get; } = ["en", "es", "de", "fr"];

    public static bool IsKnown(string? language) => language is not null && All.Contains(language, StringComparer.Ordinal);
}
