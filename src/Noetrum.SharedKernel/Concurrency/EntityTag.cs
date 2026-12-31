using System.Globalization;

namespace Noetrum.SharedKernel.Concurrency;

/// <summary>
/// Strong HTTP entity tags over a row version (Postgres <c>xmin</c>), used for ETag / If-Match optimistic
/// concurrency on every editable resource.
/// </summary>
public static class EntityTag
{
    public static string Format(ulong version) => string.Create(CultureInfo.InvariantCulture, $"\"{version}\"");

    /// <summary>Accepts one strong entity tag. <c>*</c>, lists and weak tags are rejected so every write is conditional on a specific version.</summary>
    public static bool TryParse(string? value, out ulong version)
    {
        version = 0;
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length >= 3 && trimmed[0] == '"' && trimmed[^1] == '"' &&
            ulong.TryParse(trimmed.AsSpan(1, trimmed.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out version);
    }
}
