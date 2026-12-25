using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;

namespace Noetrum.Modules.Access.Api;

internal static class MeEndpoints
{
    public static async Task<MeResponse> GetMe(
        ClaimsPrincipal user,
        RequestPermissions permissions,
        IOptionsSnapshot<SecurityOptions> options,
        CancellationToken cancellationToken)
    {
        var effective = await permissions.GetAsync(user, cancellationToken);

        var grants = effective.Permissions
            .Order(StringComparer.Ordinal)
            .Select(p => new PermissionGrantDto(p, [.. effective.ScopesFor(p).Order().Select(s => s.ToString())]))
            .ToList();

        return new MeResponse(
            user.FindFirst(options.Value.SubjectClaimType)?.Value,
            user.FindFirst("name")?.Value,
            effective.RoleKeys,
            grants);
    }
}
