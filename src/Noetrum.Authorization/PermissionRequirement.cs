using Microsoft.AspNetCore.Authorization;

namespace Noetrum.Authorization;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>Endpoint metadata naming the permission an endpoint requires (used by OpenAPI and architecture tests).</summary>
public sealed record RequiredPermissionMetadata(string Permission);

/// <summary>Endpoint metadata recording a deliberate decision that any signed-in user may call the endpoint.</summary>
public sealed class AnyAuthenticatedUserMetadata
{
    public static AnyAuthenticatedUserMetadata Instance { get; } = new();

    private AnyAuthenticatedUserMetadata()
    {
    }
}
