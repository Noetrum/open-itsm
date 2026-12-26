namespace Noetrum.Modules.Cmdb.Contracts;

/// <summary>
/// Public event catalog for configuration items. Payloads carry ids, types, statuses and changed field names, not
/// field values. Receivers need <c>cmdb.read</c> as well as <c>events.read</c>.
/// </summary>
public static class CmdbEvents
{
    public const string Created = "ci.created";

    /// <summary>The item's fields changed; retiring an item is an update whose status is <c>Retired</c>.</summary>
    public const string Updated = "ci.updated";

    public static IReadOnlyList<string> All { get; } = [Created, Updated];

    /// <param name="Status"><c>Active</c>, <c>Inactive</c> or <c>Retired</c>; more may be added, so tolerate unknown values.</param>
    /// <param name="ExternalSource">The integration that synced it, when it was created through sync.</param>
    public sealed record CreatedPayload(Guid Id, string TypeKey, string CoreTypeKey, string Status, string? ExternalSource);

    /// <param name="ChangedFields">Of <c>name</c>, <c>description</c>, <c>status</c>, <c>ownerGroupId</c> and <c>ext</c>.</param>
    /// <param name="Status">The status after the change.</param>
    public sealed record UpdatedPayload(Guid Id, string TypeKey, IReadOnlyList<string> ChangedFields, string Status);
}
