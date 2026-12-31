using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Access.Domain;

/// <summary>
/// A role defined by administrators, usually cloned from a built-in role and adjusted. Grants are
/// stored as <c>{ "permission": ["Scope", ...] }</c> so audit entries show per-permission changes.
/// </summary>
[Audited("access.role")]
public sealed class CustomRole
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 1000;

    public CustomRole(Guid id, string key, string name, string description, JsonObject grants, bool isPrivileged, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        Name = name;
        Description = description;
        Grants = grants;
        IsPrivileged = isPrivileged;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; private set; }

    public string Description { get; private set; }

    public JsonObject Grants { get; private set; }

    public bool IsPrivileged { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Postgres <c>xmin</c>; the optimistic concurrency token behind ETag / If-Match.</summary>
    [AuditIgnore]
    public ulong Version { get; private set; }

    public void Update(string name, string description, JsonObject grants, bool isPrivileged, DateTimeOffset now)
    {
        Name = name;
        Description = description;
        Grants = grants;
        IsPrivileged = isPrivileged;
        UpdatedAt = now;
    }

    public static JsonObject ToJson(IEnumerable<PermissionGrant> grants)
    {
        var json = new JsonObject();
        foreach (var group in grants.GroupBy(g => g.Permission, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            json[group.Key] = new JsonArray([.. group.Select(g => g.Scope).Distinct().Order().Select(s => (JsonNode)JsonValue.Create(s.ToString()))]);
        }

        return json;
    }
}

/// <summary>A role granted to one person or one group, optionally until <see cref="ExpiresAt"/>.</summary>
[Audited("access.role_assignment")]
public sealed class RoleAssignment
{
    public const int ReasonMaxLength = 500;

    public RoleAssignment(Guid id, string roleKey, Guid? personId, Guid? groupId, DateTimeOffset? expiresAt, string? reason, Guid assignedById, DateTimeOffset createdAt)
    {
        Id = id;
        RoleKey = roleKey;
        PersonId = personId;
        GroupId = groupId;
        ExpiresAt = expiresAt;
        Reason = reason;
        AssignedById = assignedById;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string RoleKey { get; private init; }

    public Guid? PersonId { get; private init; }

    public Guid? GroupId { get; private init; }

    public DateTimeOffset? ExpiresAt { get; private init; }

    public string? Reason { get; private init; }

    public Guid AssignedById { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public bool IsActiveAt(DateTimeOffset now) => ExpiresAt is null || ExpiresAt > now;
}
