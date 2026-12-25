using Microsoft.AspNetCore.Builder;

namespace Noetrum.Authorization;

public static class EndpointAuthorizationExtensions
{
    /// <summary>Requires the caller to hold <paramref name="permission"/> at any scope. Row-level scope filtering is applied by the query.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        return builder
            .WithMetadata(new RequiredPermissionMetadata(permission))
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
    }

    /// <summary>Explicitly allows any signed-in user. Use sparingly, e.g. for "who am I" endpoints.</summary>
    public static TBuilder AllowAnyAuthenticatedUser<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder
            .WithMetadata(AnyAuthenticatedUserMetadata.Instance)
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser());
}
