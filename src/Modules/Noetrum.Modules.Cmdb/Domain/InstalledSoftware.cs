namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>A version of a program on an item. Several versions can be installed side by side.</summary>
public sealed class InstalledSoftware
{
    public const int VersionMaxLength = 100;

    public InstalledSoftware(Guid itemId, Guid titleId, string version, DateTimeOffset firstSeenAt)
    {
        ItemId = itemId;
        TitleId = titleId;
        Version = version;
        FirstSeenAt = firstSeenAt;
    }

    public Guid ItemId { get; private init; }

    public Guid TitleId { get; private init; }

    /// <summary>Empty when unknown.</summary>
    public string Version { get; private init; }

    public DateTimeOffset FirstSeenAt { get; private init; }
}

/// <summary>That an item's software was reported, by which integration and when. An item without one was never asked.</summary>
public sealed class SoftwareInventory
{
    public SoftwareInventory(Guid itemId, string source, DateTimeOffset reportedAt)
    {
        ItemId = itemId;
        Source = source;
        ReportedAt = reportedAt;
    }

    public Guid ItemId { get; private init; }

    /// <summary>The client id of the integration that reported last. Its list replaced the one before, whoever sent that.</summary>
    public string Source { get; private init; }

    public DateTimeOffset ReportedAt { get; private init; }
}
