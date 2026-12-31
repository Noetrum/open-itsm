using System.Security.Claims;
using Microsoft.AspNetCore.Builder;

namespace Noetrum.Authorization;

/// <summary>
/// Device agents sign in as their fleet's integration client, with a key of their own that stands for one device. Their keys sit on
/// machines other people control, so they reach only the endpoints marked with <see cref="AgentEndpointExtensions.AllowAgents"/>.
/// </summary>
public static class AgentPrincipals
{
    /// <summary>Claim carrying the external id of the only device the caller may report. It only ever narrows what a caller can do.</summary>
    public const string DeviceClaimType = "noetrum_device";

    /// <summary>The device the caller is confined to, or null for callers that aren't agents.</summary>
    public static string? GetDevice(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindFirst(DeviceClaimType)?.Value;
    }
}

/// <summary>Marks an endpoint that device agents may call, and that keeps them to their own device.</summary>
public sealed class AllowsAgentsMetadata;

public static class AgentEndpointExtensions
{
    /// <summary>
    /// Lets device agents call the endpoint, if they hold its permission too. The endpoint must check
    /// <see cref="Caller.AgentDevice"/> itself.
    /// </summary>
    public static TBuilder AllowAgents<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowsAgentsMetadata());
}
