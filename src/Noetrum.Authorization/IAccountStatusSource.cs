using System.Security.Claims;

namespace Noetrum.Authorization;

/// <summary>
/// Says whether a signed-in person was deactivated in Noetrum. Their token can outlive that, so they get no
/// permissions at all: not Self-Service, and no roles from their token's groups or the configuration. A source that
/// fails throws, so the request fails rather than letting them through.
/// </summary>
public interface IAccountStatusSource
{
    ValueTask<bool> IsDeactivatedAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
}
