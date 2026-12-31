namespace Noetrum.Modules.People.Contracts;

/// <summary>
/// The columns someone chose for a list: field paths such as <c>priority</c> or <c>ext.serial_number</c>, in order. Fields come
/// and go and only the web app knows how to show them, so a key is checked for its form, not for whether the field exists.
/// </summary>
public static class ListColumns
{
    public const int MaxColumns = 30;
    public const int KeyMaxLength = 100;

    /// <summary>Room for the most columns with the longest keys, and their separators.</summary>
    public const int StoredMaxLength = MaxColumns * (KeyMaxLength + 1);

    /// <summary>What's wrong with the columns; null when they can be saved.</summary>
    public static string? Problem(IReadOnlyList<string>? columns)
    {
        if (columns is null)
        {
            return null;
        }

        if (columns.Count > MaxColumns)
        {
            return $"Choose at most {MaxColumns} columns.";
        }

        if (!columns.All(IsKey))
        {
            return $"A column is a field's path of at most {KeyMaxLength} letters, digits, dots, dashes and underscores.";
        }

        return columns.Distinct(StringComparer.Ordinal).Count() == columns.Count ? null : "Each column can be chosen once.";
    }

    /// <summary>As stored; null for the list's default columns.</summary>
    public static string? Join(IReadOnlyList<string>? columns) => columns is { Count: > 0 } ? string.Join(',', columns) : null;

    public static IReadOnlyList<string>? Split(string? stored) => stored?.Split(',');

    private static bool IsKey(string? key) =>
        key is { Length: > 0 and <= KeyMaxLength } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
}
