using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

public sealed record CiGroupDto(Guid Id, string Name);

/// <param name="ExternalSource">The integration (client id) that syncs this item, if any.</param>
/// <param name="ExternalId">The item's id in that integration's system.</param>
public sealed record ConfigurationItemDto(
    Guid Id,
    string TypeKey,
    string CoreTypeKey,
    string Name,
    string? Description,
    CiStatus Status,
    CiGroupDto? OwnerGroup,
    JsonObject Ext,
    string? ExternalSource,
    string? ExternalId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A configuration item in a list: everything but its extension fields.</summary>
public sealed record ConfigurationItemSummaryDto(Guid Id, string TypeKey, string Name, CiStatus Status, DateTimeOffset UpdatedAt);

/// <param name="NextBefore">Pass as <c>before</c> for the next page; <c>null</c> on the last page and for searches.</param>
public sealed record ConfigurationItemPage(IReadOnlyList<ConfigurationItemSummaryDto> Items, Guid? NextBefore);

/// <param name="Status">Defaults to Active.</param>
public sealed record CreateConfigurationItemRequest(string? TypeKey, string? Name, string? Description, CiStatus? Status, Guid? OwnerGroupId, JsonObject? Ext);

/// <summary>Replaces the item's fields; its type can't change.</summary>
public sealed record UpdateConfigurationItemRequest(string? Name, string? Description, CiStatus? Status, Guid? OwnerGroupId, JsonObject? Ext);

/// <param name="Type">Only this type and the types derived from it.</param>
/// <param name="Q">Words to find in the name and description (web search syntax), best match first.</param>
public sealed record ConfigurationItemQuery(string? Type, CiStatus? Status, string? Q, Guid? Before, int? Limit);

public sealed record VersionedConfigurationItem(ConfigurationItemDto Item, uint Version);

/// <summary>Read "source kind target", e.g. <c>billing-app RunsOn web-01</c>.</summary>
public sealed record CreateRelationshipRequest(RelationshipKind? Kind, Guid? TargetId);

/// <param name="Direction"><c>Outgoing</c> when the item is the source, <c>Incoming</c> when it's the target.</param>
/// <param name="Other">The item at the other end.</param>
public sealed record RelationshipDto(Guid Id, RelationshipKind Kind, RelationshipDirection Direction, ConfigurationItemSummaryDto Other, DateTimeOffset CreatedAt);

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RelationshipDirection>))]
public enum RelationshipDirection
{
    Outgoing = 0,
    Incoming = 1,
}

/// <summary>A work item linked to a configuration item, among those the caller may read.</summary>
public sealed record LinkedWorkItemDto(Guid Id, string Number, string TypeKey, string Title, string Status, string StateCategory);

/// <param name="Created"><c>true</c> when the upsert created the item.</param>
public sealed record UpsertedConfigurationItem(VersionedConfigurationItem Item, bool Created);
