namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Limits that keep one item or work item from growing lists every reader has to load.</summary>
public sealed class CmdbOptions
{
    public const string SectionName = "Cmdb";

    /// <summary>Relationships an item may have, counting both directions.</summary>
    public int MaxRelationshipsPerItem { get; set; } = 500;

    /// <summary>Configuration items one work item may be linked to.</summary>
    public int MaxLinksPerWorkItem { get; set; } = 100;

    public bool IsValid() => MaxRelationshipsPerItem is >= 1 and <= 10_000 && MaxLinksPerWorkItem is >= 1 and <= 1_000;
}
