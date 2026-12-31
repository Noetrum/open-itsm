namespace Noetrum.Modules.ServiceDesk;

/// <summary>Which files can be attached to work items (<c>Attachments</c>). The size and number are system settings.</summary>
public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    /// <summary>Files that run something when they're opened, mostly on Windows.</summary>
    private static readonly string[] DefaultBlockedExtensions =
    [
        ".appx", ".bat", ".chm", ".cmd", ".com", ".cpl", ".dll", ".exe", ".hta", ".jar", ".js", ".jse", ".lnk", ".msi", ".msix", ".msp",
        ".pif", ".ps1", ".psm1", ".reg", ".scf", ".scr", ".sys", ".url", ".vb", ".vbe", ".vbs", ".wsf", ".wsh",
    ];

    /// <summary>File name endings that are refused, separated by commas, instead of the built-in list. Empty refuses none.</summary>
    public string? BlockedExtensions { get; set; }

    internal bool IsValid() => Parsed().All(e => e.Length > 1 && e[0] == '.');

    /// <summary>The blocked ending the file has, or null.</summary>
    internal string? BlockedEnding(string fileName) =>
        Parsed().FirstOrDefault(e => fileName.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private string[] Parsed() => BlockedExtensions?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? DefaultBlockedExtensions;
}
