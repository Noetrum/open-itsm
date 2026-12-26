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

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public uint Version { get; private set; }

    public void Update(string name, string? description, CiStatus status, Guid? ownerGroupId, JsonObject ext, DateTimeOffset at)
    {
        (Name, Description, Status, OwnerGroupId, Ext, UpdatedAt) = (name, description, status, ownerGroupId, ext, at);
    }
}
