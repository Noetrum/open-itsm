using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Patch">What it changes: <c>status</c>, <c>ownerGroupId</c> and extension fields under <c>ext</c>. Null clears a field.</param>
/// <param name="Roles">Keys of the roles that may see and run it; empty for everyone who can change configuration items.</param>
public sealed record CiCommandDto(
    Guid Id, string Key, string TypeKey, string Name, JsonObject Patch, int Order, bool IsActive, DateTimeOffset UpdatedAt, IReadOnlyList<string> Roles);

public sealed record VersionedCiCommand(CiCommandDto Command, ulong Version);

public sealed record CreateCiCommandRequest(
    string Key, string TypeKey, string Name, JsonObject Patch, int Order = 0, bool IsActive = true, IReadOnlyList<string>? Roles = null);

/// <param name="Roles">Omit to keep the roles as they are, so a client that doesn't know them can't open the command to everyone.</param>
public sealed record UpdateCiCommandRequest(
    string TypeKey, string Name, JsonObject Patch, int Order = 0, bool IsActive = true, IReadOnlyList<string>? Roles = null);

/// <summary>Which items to consider: these ids, or everything the list's own conditions match.</summary>
/// <param name="Type">As for the list: only this type and the types derived from it.</param>
/// <param name="Q">As for the list: words in the name and description.</param>
/// <param name="SeenBefore">As for the list: only synced items last seen before this time.</param>
/// <param name="Expiring">As for the list: only items with a date that ends soon.</param>
/// <param name="Filter">As for the list: a JSON Logic expression.</param>
public sealed record PreviewCiCommandRequest(
    IReadOnlyList<Guid>? ItemIds = null, string? Type = null, CiStatus? Status = null, string? Q = null, DateTimeOffset? SeenBefore = null, bool Expiring = false, string? Filter = null)
{
    [JsonIgnore]
    internal bool HasConditions => Type is not null || Status is not null || Q is not null || SeenBefore is not null || Expiring || Filter is not null;
}

/// <param name="Total">How many items were chosen.</param>
/// <param name="Items">Those the command can be run on, newest first.</param>
/// <param name="OtherType">Chosen items the command isn't for, because of their type.</param>
/// <param name="NotAllowed">Chosen items that don't exist, or that another integration syncs when the caller is one.</param>
public sealed record CiCommandPreview(int Total, IReadOnlyList<CiCommandTarget> Items, int OtherType, int NotAllowed);

/// <param name="IsSynced">An integration syncs it, and its next sync can replace the change.</param>
public sealed record CiCommandTarget(Guid Id, string Name, string TypeKey, bool IsSynced);

/// <param name="ItemIds">The items to run on, usually those of a preview.</param>
public sealed record RunCiCommandRequest(IReadOnlyList<Guid> ItemIds);

/// <summary>Which items a bulk update would change: these ids, or everything the list's own conditions match.</summary>
/// <param name="TypeKey">Only items of this type and the types derived from it.</param>
/// <param name="Target">The items to consider, as for a command.</param>
public sealed record PreviewCiBulkUpdateRequest(string TypeKey, PreviewCiCommandRequest Target);

/// <param name="TypeKey">Only items of this type and the types derived from it are changed.</param>
/// <param name="ItemIds">The items to change, usually those of a preview.</param>
/// <param name="Patch">What to set: <c>name</c>, <c>description</c>, <c>status</c>, <c>ownerGroupId</c> and extension fields under <c>ext</c>. Null clears a field.</param>
public sealed record CiBulkUpdateRequest(string TypeKey, IReadOnlyList<Guid> ItemIds, JsonObject Patch);

[JsonConverter(typeof(JsonStringEnumConverter<CiCommandOutcome>))]
public enum CiCommandOutcome
{
    /// <summary>The item now has the command's values, including when it already had them.</summary>
    Applied,
    Skipped,
}

/// <param name="Name">Null when the item doesn't exist.</param>
/// <param name="Reason">Why a skipped item wasn't changed, or what undoing left as it is.</param>
public sealed record CiCommandItemResult(Guid Id, string? Name, CiCommandOutcome Outcome, string? Reason);

/// <param name="RunId">What to undo it by; null when no field changed, and for an undo itself.</param>
public sealed record CiCommandRunResult(int Applied, int Skipped, IReadOnlyList<CiCommandItemResult> Items, Guid? RunId = null);
