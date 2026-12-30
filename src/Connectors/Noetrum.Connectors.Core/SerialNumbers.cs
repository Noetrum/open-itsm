namespace Noetrum.Connectors.Core;

internal static class SerialNumbers
{
    /// <summary>What makers leave in the serial number when they don't set one, in lower case without spaces and punctuation. Noetrum ignores the same ones.</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.Ordinal)
    {
        "defaultstring", "tobefilledbyoem", "systemserialnumber", "chassisserialnumber", "baseboardserialnumber", "serialnumber", "notspecified",
        "notapplicable", "notavailable", "notsettable", "none", "null", "unknown", "invalid", "empty", "na", "oem", "123456789", "0123456789", "1234567890",
    };

    /// <summary>The serial number in upper case, or null when it doesn't identify a device.</summary>
    public static string? Usable(string? value)
    {
        var serial = new string([.. (value ?? string.Empty).Where(c => !char.IsControl(c))]).Trim().ToUpperInvariant();
        var letters = new string([.. serial.Where(char.IsLetterOrDigit)]).ToLowerInvariant();
        return serial.Length > 100 || letters.Length < 4 || letters.Distinct().Count() == 1 || Placeholders.Contains(letters) ? null : serial;
    }
}
