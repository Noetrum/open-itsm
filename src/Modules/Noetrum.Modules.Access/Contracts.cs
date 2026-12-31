namespace Noetrum.Modules.Access;

public sealed record MeResponse(string? Subject, string? Name, IReadOnlyList<string> Roles, IReadOnlyList<PermissionGrantDto> Permissions);

public sealed record PermissionGrantDto(string Permission, IReadOnlyList<string> Scopes);

public sealed record RoleDto(string Key, string Name, string Description, bool IsPrivileged, bool IsBuiltIn, IReadOnlyList<GrantDto> Grants);

/// <param name="Scope"><c>Own</c>, <c>Assigned</c>, <c>Group</c> or <c>All</c>. Unscoped permissions only accept <c>All</c> (the default).</param>
public sealed record GrantDto(string Permission, string? Scope);

/// <summary>A role with its concurrency token (served as the ETag). Built-in roles have none: they can't be edited.</summary>
public sealed record VersionedRole(RoleDto Role, ulong? Version);

public sealed record PermissionDto(string Name, string Description, bool IsScoped, bool IsPrivileged);

/// <param name="CloneFrom">Copy grants from this role when <paramref name="Grants"/> is omitted.</param>
public sealed record CreateRoleRequest(string? Key, string? Name, string? Description, IReadOnlyList<GrantDto>? Grants, string? CloneFrom);

public sealed record UpdateRoleRequest(string? Name, string? Description, IReadOnlyList<GrantDto>? Grants);

/// <summary>Set exactly one of <paramref name="PersonId"/> and <paramref name="GroupId"/>. <paramref name="ExpiresAt"/> is required for privileged roles.</summary>
public sealed record AssignRoleRequest(string? RoleKey, Guid? PersonId, Guid? GroupId, DateTimeOffset? ExpiresAt, string? Reason);

public sealed record NamedRefDto(Guid Id, string Name);

public sealed record RoleAssignmentDto(
    Guid Id,
    string RoleKey,
    string RoleName,
    bool IsPrivileged,
    NamedRefDto? Person,
    NamedRefDto? Group,
    DateTimeOffset? ExpiresAt,
    bool IsActive,
    string? Reason,
    NamedRefDto AssignedBy,
    DateTimeOffset CreatedAt);

public enum AccessErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record AccessError(AccessErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static AccessError Invalid(string field, string message) => new(AccessErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static AccessError NotFound(string message) => Single(AccessErrorKind.NotFound, message);

    public static AccessError Forbidden(string message) => Single(AccessErrorKind.Forbidden, message);

    public static AccessError Conflict(string message) => Single(AccessErrorKind.Conflict, message);

    public static AccessError PreconditionRequired { get; } =
        Single(AccessErrorKind.PreconditionRequired, "Send If-Match with the ETag from your last read of this role.");

    public static AccessError PreconditionFailed { get; } =
        Single(AccessErrorKind.PreconditionFailed, "The role changed since you read it. Re-read it and try again.");

    private static AccessError Single(AccessErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record AccessResult<T>(T? Value, AccessError? Error)
{
    public static implicit operator AccessResult<T>(AccessError error) => new(default, error);

    public static implicit operator AccessResult<T>(T value) => new(value, null);
}
