namespace Noetrum.Modules.Access;

public sealed record MeResponse(string? Subject, string? Name, IReadOnlyList<string> Roles, IReadOnlyList<PermissionGrantDto> Permissions);

public sealed record PermissionGrantDto(string Permission, IReadOnlyList<string> Scopes);

public sealed record RoleDto(string Key, string Name, string Description, bool IsPrivileged, bool IsBuiltIn, IReadOnlyList<GrantDto> Grants);

public sealed record GrantDto(string Permission, string Scope);

public sealed record PermissionDto(string Name, string Description, bool IsScoped);
