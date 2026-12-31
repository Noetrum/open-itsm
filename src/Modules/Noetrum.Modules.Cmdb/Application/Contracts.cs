using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

public sealed record CiGroupDto(Guid Id, string Name);

/// <summary>An integration that syncs an item.</summary>
/// <param name="Source">The integration's client id.</param>
/// <param name="ExternalId">The item's id in its system.</param>
/// <param name="MissingSince">When it reported that its system no longer has the item; null while it does.</param>
public sealed record CiSourceDto(string Source, string ExternalId, DateTimeOffset LinkedAt, DateTimeOffset? LastSeenAt, DateTimeOffset? MissingSince);

/// <param name="ExternalSource">The first integration (client id) linked of those that sync this item, if any.</param>
/// <param name="ExternalId">The item's id in that integration's system.</param>
/// <param name="LastSeenAt">When any of its integrations last sent it.</param>
/// <param name="MissingSince">When the last of its integrations reported that its system no longer has the item; null while any still does.</param>
/// <param name="Sources">Every integration that syncs the item, first linked first.</param>
/// <param name="FieldSources">
/// Who set each field that has a value: <c>name</c>, <c>description</c>, <c>status</c>, <c>ownerGroupId</c> or <c>ext.&lt;key&gt;</c> to
/// <c>people</c> or <c>client:&lt;client id&gt;</c>. Fields the type's rules filled in aren't listed.
/// </param>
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
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? MissingSince,
    IReadOnlyList<CiSourceDto> Sources,
    IReadOnlyDictionary<string, string> FieldSources);

/// <summary>A configuration item another record refers to, in short.</summary>
/// <param name="LastSeenAt">When the owning integration's sync last sent it; null for items no sync manages.</param>
public sealed record ConfigurationItemSummaryDto(Guid Id, string TypeKey, string Name, CiStatus Status, DateTimeOffset UpdatedAt, DateTimeOffset? LastSeenAt);

/// <summary>A configuration item in the list, with what its columns can show.</summary>
/// <param name="LastSeenAt">When the owning integration's sync last sent it; null for items no sync manages.</param>
/// <param name="MissingSince">When a complete sync first came without it; null while it's still reported.</param>
public sealed record ConfigurationItemListItemDto(
    Guid Id,
    string TypeKey,
    string Name,
    CiStatus Status,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastSeenAt,
    string? Description,
    CiGroupDto? OwnerGroup,
    JsonObject Ext,
    string? ExternalSource,
    string? ExternalId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? MissingSince);

/// <param name="NextBefore">Pass as <c>before</c> for the next page; <c>null</c> on the last page and for searches.</param>
public sealed record ConfigurationItemPage(IReadOnlyList<ConfigurationItemListItemDto> Items, Guid? NextBefore);

/// <param name="Status">Defaults to Active.</param>
public sealed record CreateConfigurationItemRequest(string? TypeKey, string? Name, string? Description, CiStatus? Status, Guid? OwnerGroupId, JsonObject? Ext);

/// <param name="Rows">Up to 500 items to create, each as for a single create.</param>
/// <param name="DryRun">Validate every row and report what would happen, without saving anything.</param>
public sealed record ImportConfigurationItemsRequest(IReadOnlyList<CreateConfigurationItemRequest?>? Rows, bool DryRun = false);

/// <summary>What an import did with a row.</summary>
/// <remarks>A code vocabulary that may gain values; show unknown outcomes as they are.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CiImportOutcome>))]
public enum CiImportOutcome
{
    /// <summary>A new item was created.</summary>
    Created,

    /// <summary>An item of the same type and name already exists; it was left alone.</summary>
    Existing,

    /// <summary>A dry run: the row is valid and would create an item.</summary>
    WouldCreate,
}

/// <param name="Row">The row's position in the request, from 0.</param>
/// <param name="Id">The created or existing item; null in a dry run for new items.</param>
public sealed record CiImportRowResult(int Row, CiImportOutcome Outcome, Guid? Id);

public sealed record CiImportResult(bool DryRun, int Created, int Existing, IReadOnlyList<CiImportRowResult> Rows);

/// <summary>Replaces the item's fields; its type can't change.</summary>
public sealed record UpdateConfigurationItemRequest(string? Name, string? Description, CiStatus? Status, Guid? OwnerGroupId, JsonObject? Ext);

/// <param name="Type">Only this type and the types derived from it.</param>
/// <param name="Q">Words to find in the name and description (web search syntax), best match first.</param>
/// <param name="SeenBefore">Only synced items their integration last sent before this time: the stale ones.</param>
/// <param name="Expiring">Only items in use whose certificate, warranty or support ends within the reminder period, or ended in the last week.</param>
/// <param name="Filter">JSON Logic expression over the fields in <see cref="ConfigurationItemFilter.Fields"/>, on top of the other conditions.</param>
public sealed record ConfigurationItemQuery(
    string? Type, CiStatus? Status, string? Q, Guid? Before, int? Limit, DateTimeOffset? SeenBefore = null, bool Expiring = false, string? Filter = null);

public sealed record VersionedConfigurationItem(ConfigurationItemDto Item, ulong Version);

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
/// <param name="Matched">An existing unlinked item was recognized by its type's identification rules and linked, or one other integrations sync was joined.</param>
public sealed record UpsertedConfigurationItem(VersionedConfigurationItem Item, bool Created, bool Matched = false);
