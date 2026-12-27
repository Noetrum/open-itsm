using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <remarks>A code vocabulary that may gain values; show values you don't know as they are.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CiStatus>))]
public enum CiStatus
{
    /// <summary>In service.</summary>
    Active = 0,

    /// <summary>Not in service right now (in stock, under maintenance).</summary>
    Inactive = 1,

    /// <summary>Decommissioned. Kept, with its relationships and links, for history.</summary>
    Retired = 2,
}

/// <summary>
/// Something IT manages: a computer, server, application, or an admin-defined type deriving from one. Core fields are
/// columns; admin-defined fields live in <see cref="Ext"/>, validated by the type's schema and rules.
/// </summary>
[Audited("cmdb.item")]
public sealed class ConfigurationItem
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const int ExternalSourceMaxLength = 200;
    public const int ExternalIdMaxLength = 200;

    /// <summary>How often a sync that changes nothing records that it still saw the item.</summary>
    public static readonly TimeSpan SeenResolution = TimeSpan.FromHours(1);

    public ConfigurationItem(Guid id, string typeKey, string coreTypeKey, string name, string? description, CiStatus status, Guid? ownerGroupId, JsonObject ext, DateTimeOffset createdAt)
    {
        Id = id;
        TypeKey = typeKey;
        CoreTypeKey = coreTypeKey;
        Name = name;
        Description = description;
        Status = status;
        OwnerGroupId = ownerGroupId;
        Ext = ext;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary>The nearest core type, e.g. <c>server</c> for <c>linux_server</c>.</summary>
    public string CoreTypeKey { get; private init; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public CiStatus Status { get; private set; }

    /// <summary>The group that supports it.</summary>
    public Guid? OwnerGroupId { get; private set; }

    public JsonObject Ext { get; private set; }

    /// <summary>The integration (client id) that owns <see cref="ExternalId"/>; null for items made by people.</summary>
    public string? ExternalSource { get; private set; }

    /// <summary>The item's id in the integration's own system, unique per integration.</summary>
    public string? ExternalId { get; private set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// When the owning integration's sync last sent this item; null if no sync ever has. Items a sync stops sending
    /// grow stale instead of being deleted. Precise to <see cref="SeenResolution"/> when nothing changes.
    /// </summary>
    [AuditIgnore]
    public DateTimeOffset? LastSeenAt { get; private set; }

    /// <summary>When the owning integration reported that its system no longer has the item; null while it does.</summary>
    [AuditIgnore]
    public DateTimeOffset? MissingSince { get; private set; }

    /// <summary>The status to give back when a missing item is synced again; null if being missing didn't change it.</summary>
    [AuditIgnore]
    public CiStatus? StatusBeforeMissing { get; private set; }

    [AuditIgnore]
    public uint Version { get; private set; }

    public void LinkExternal(string source, string externalId) => (ExternalSource, ExternalId) = (source, externalId);

    /// <summary>Detaches the item from its integration: it's then edited by people only, and never stale.</summary>
    public void UnlinkExternal() => (ExternalSource, ExternalId, LastSeenAt, MissingSince, StatusBeforeMissing) = (null, null, null, null, null);

    /// <summary>Records that the integration's system no longer has the item, putting it in <paramref name="status"/> if given. A retired item stays retired.</summary>
    public void MarkMissing(CiStatus? status, DateTimeOffset at)
    {
        MissingSince = at;
        if (status is { } missing && missing != Status && Status != CiStatus.Retired)
        {
            (StatusBeforeMissing, Status, UpdatedAt) = (Status, missing, at);
        }
    }

    /// <summary>A person chose the status of a missing item, so it isn't put back when the item returns.</summary>
    public void KeepStatus() => StatusBeforeMissing = null;

    /// <summary>Records a sync sending the item. Unless <paramref name="always"/>, skipped (false) within <see cref="SeenResolution"/>.</summary>
    public bool MarkSeen(DateTimeOffset at, bool always)
    {
        if (!always && MissingSince is null && LastSeenAt is { } seen && at - seen < SeenResolution)
        {
            return false;
        }

        (LastSeenAt, MissingSince, StatusBeforeMissing) = (at, null, null);
        return true;
    }

    /// <summary>1-200 characters, without slashes, control characters or surrounding spaces (it appears in URLs).</summary>
    public static bool IsValidExternalId(string? externalId) =>
        externalId is { Length: > 0 and <= ExternalIdMaxLength }
        && externalId.Trim().Length == externalId.Length
        && !externalId.Any(c => char.IsControl(c) || c is '/' or '\\');

    public void Update(string name, string? description, CiStatus status, Guid? ownerGroupId, JsonObject ext, DateTimeOffset at)
    {
        (Name, Description, Status, OwnerGroupId, Ext, UpdatedAt) = (name, description, status, ownerGroupId, ext, at);
    }
}
