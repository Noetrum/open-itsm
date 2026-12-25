namespace Noetrum.Authorization;

/// <summary>
/// Looks up registered integration clients (Integrations module). A client that isn't registered, or is
/// disabled, is reported as null and gets no permissions. A source that fails throws, so the request fails
/// rather than running with partial permissions.
/// </summary>
public interface IServiceClientSource
{
    ValueTask<ServiceClient?> FindAsync(string clientId, CancellationToken cancellationToken);
}

/// <summary>An enabled, registered integration client.</summary>
/// <param name="Permissions">Permission names granted to the client. Service principals hold them at scope <c>All</c>.</param>
/// <param name="RateLimitPerMinute">The client's request limit, or null for the configured default.</param>
public sealed record ServiceClient(string ClientId, string Name, IReadOnlyList<string> Permissions, int? RateLimitPerMinute);
