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

    private readonly List<ItemSource> _sources = [];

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

    /// <summary>The integrations that sync it, in the order they were linked. The authority on links; the columns below summarize it.</summary>
    public IReadOnlyList<ItemSource> Sources => _sources;

    /// <summary>
    /// Who last set each field that has a value: <c>name</c>, <c>description</c>, <c>status</c>, <c>ownerGroupId</c> or
    /// <c>ext.&lt;key&gt;</c> to <see cref="SourcePrecedence.People"/> or <c>client:&lt;client id&gt;</c>. Fields the type's
    /// rules filled in aren't listed.
    /// </summary>
    [AuditIgnore]
    public JsonObject FieldSources { get; private set; } = [];

    /// <summary>The first integration (client id) linked of those that sync it; null when none does.</summary>
    public string? ExternalSource { get; private set; }

    /// <summary>The item's id in <see cref="ExternalSource"/>'s own system, unique per integration.</summary>
    public string? ExternalId { get; private set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// When any integration's sync last sent this item; null if no sync ever has. Items a sync stops sending
    /// grow stale instead of being deleted. Precise to <see cref="SeenResolution"/> when nothing changes.
    /// </summary>
    [AuditIgnore]
    public DateTimeOffset? LastSeenAt { get; private set; }

    /// <summary>When the last of its integrations reported that its system no longer has the item; null while any still does.</summary>
    [AuditIgnore]
    public DateTimeOffset? MissingSince { get; private set; }

    /// <summary>The status to give back when a missing item is synced again; null if being missing didn't change it.</summary>
    [AuditIgnore]
    public CiStatus? StatusBeforeMissing { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    public ItemSource? SourceOf(string? clientId) => _sources.Find(s => s.Source == clientId);

    /// <summary>Links the item to an integration that has just sent it.</summary>
    public void LinkExternal(Guid linkId, string source, string externalId, DateTimeOffset at)
    {
        _sources.Add(new ItemSource(linkId, Id, source, externalId, at) { LastSeenAt = at });
        Summarize();
    }

    /// <summary>Detaches the item from an integration. With none left it's edited by people only, and never stale.</summary>
    public void UnlinkExternal(ItemSource link)
    {
        _sources.Remove(link);
        Summarize();
        if (MissingSince is null)
        {
            StatusBeforeMissing = null;
        }
    }

    /// <summary>
    /// Records that one integration's system no longer has the item, and the status it asks for. The status is for the
    /// caller to apply with <see cref="ApplyMissingStatus"/>, once none of them has the item.
    /// </summary>
    public void MarkMissing(ItemSource link, CiStatus? status, DateTimeOffset at)
    {
        (link.MissingSince, link.MissingStatus) = (at, status);
        Summarize();
    }

    /// <summary>Puts a missing item in a status until it returns. A retired item stays retired.</summary>
    public void ApplyMissingStatus(CiStatus status, DateTimeOffset at)
    {
        if (status != Status && Status != CiStatus.Retired)
        {
            (StatusBeforeMissing, Status, UpdatedAt) = (Status, status, at);
        }
    }

    /// <summary>A person chose the status of a missing item, so it isn't put back when the item returns.</summary>
    public void KeepStatus() => StatusBeforeMissing = null;

    /// <summary>Records an integration's sync sending the item. Unless <paramref name="always"/>, skipped (false) within <see cref="SeenResolution"/>.</summary>
    public bool MarkSeen(ItemSource link, DateTimeOffset at, bool always)
    {
        if (!always && link.MissingSince is null && StatusBeforeMissing is null && link.LastSeenAt is { } seen && at - seen < SeenResolution)
        {
            return false;
        }

        (link.LastSeenAt, link.MissingSince, link.MissingStatus) = (at, null, null);
        StatusBeforeMissing = null;
        Summarize();
        return true;
    }

    public void SetFieldSources(JsonObject fieldSources) => FieldSources = fieldSources;

    private void Summarize()
    {
        var first = _sources.OrderBy(s => s.LinkedAt).ThenBy(s => s.Source, StringComparer.Ordinal).FirstOrDefault();
        (ExternalSource, ExternalId) = (first?.Source, first?.ExternalId);
        LastSeenAt = _sources.Max(s => s.LastSeenAt);
        MissingSince = _sources.Exists(s => s.MissingSince is null) ? null : _sources.Max(s => s.MissingSince);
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
