using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>An integration that syncs an item, and the item's id in that integration's system.</summary>
[Audited("cmdb.item_source")]
public sealed class ItemSource
{
    public ItemSource(Guid id, Guid itemId, string source, string externalId, DateTimeOffset linkedAt)
    {
        Id = id;
        ItemId = itemId;
        Source = source;
        ExternalId = externalId;
        LinkedAt = linkedAt;
    }

    public Guid Id { get; private init; }

    public Guid ItemId { get; private init; }

    /// <summary>The integration's client id.</summary>
    public string Source { get; private init; }

    public string ExternalId { get; private init; }

    [AuditIgnore]
    public DateTimeOffset LinkedAt { get; private init; }

    /// <summary>When this integration last sent the item. Precise to <see cref="ConfigurationItem.SeenResolution"/>.</summary>
    [AuditIgnore]
    public DateTimeOffset? LastSeenAt { get; internal set; }

    /// <summary>When this integration reported that its system no longer has the item; null while it does.</summary>
    [AuditIgnore]
    public DateTimeOffset? MissingSince { get; internal set; }

    /// <summary>The status it asked for in that report, used once no integration has the item; null when it asked for none.</summary>
    [AuditIgnore]
    public CiStatus? MissingStatus { get; internal set; }
}
