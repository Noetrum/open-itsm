namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Limits that keep one item or work item from growing lists every reader has to load.</summary>
public sealed class CmdbOptions
{
    public const string SectionName = "Cmdb";

    /// <summary>The most <see cref="MaxRelationshipsPerItem"/> can be set to, here or in the system settings.</summary>
    public const int HighestMaxRelationshipsPerItem = 10_000;

    /// <summary>Relationships an item may have, counting both directions, unless an administrator saved another limit in the system settings.</summary>
    public int MaxRelationshipsPerItem { get; set; } = 500;

    /// <summary>The most <see cref="MaxLinksPerWorkItem"/> can be set to, here or in the system settings.</summary>
    public const int HighestMaxLinksPerWorkItem = 1_000;

    /// <summary>Configuration items one work item may be linked to, unless an administrator saved another limit in the system settings.</summary>
    public int MaxLinksPerWorkItem { get; set; } = 100;

    /// <summary>Whether this process sends expiry reminders. Several instances may; one at a time does.</summary>
    public bool RunExpiryReminders { get; set; } = true;

    public bool IsValid() => MaxRelationshipsPerItem is >= 1 and <= HighestMaxRelationshipsPerItem && MaxLinksPerWorkItem is >= 1 and <= HighestMaxLinksPerWorkItem;
}
