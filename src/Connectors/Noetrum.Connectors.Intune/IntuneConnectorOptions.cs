using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Intune;

/// <summary>Which devices to sync, and as what.</summary>
internal sealed class IntuneOptions
{
    public const string SectionName = "Intune";

    /// <summary>Also sync devices people own themselves. Off by default: what's on them is personal data.</summary>
    public bool IncludePersonal { get; set; }

    /// <summary>The configuration item type for Windows, macOS, Linux and ChromeOS devices: <c>computer</c> or a type derived from it.</summary>
    public string ComputerType { get; set; } = "computer";

    /// <summary>The type for phones and tablets: <c>mobile_device</c> or a type derived from it.</summary>
    public string MobileType { get; set; } = "mobile_device";

    internal bool IsValid() => !string.IsNullOrWhiteSpace(ComputerType) && !string.IsNullOrWhiteSpace(MobileType);
}

/// <summary>What to do with items whose device is no longer in Intune.</summary>
internal enum MissingDevices
{
    /// <summary>Record it and leave the status alone.</summary>
    Keep,
    Inactive,
    Retired,
}

internal sealed class SyncOptions : ScheduleOptions
{
    /// <summary>The status of items whose device is gone. Intune can remove devices that were only offline for long, so they aren't retired by default.</summary>
    public MissingDevices MissingDevices { get; set; } = MissingDevices.Inactive;

    /// <summary>
    /// The share of synced items one run may report missing (or five, if that's more). Above it none are, in case Intune
    /// was misread or the scope was changed by mistake. Raise it for a run that is meant to remove more.
    /// </summary>
    public int MaxMissingPercent { get; set; } = 10;

    internal override bool IsValid() => base.IsValid() && Enum.IsDefined(MissingDevices) && MaxMissingPercent is >= 0 and <= 100;
}
