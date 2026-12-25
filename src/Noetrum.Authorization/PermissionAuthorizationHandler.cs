using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

internal sealed class PermissionAuthorizationHandler(
    RequestPermissions requestPermissions,
    PermissionCatalog catalog,
    IOptionsMonitor<SecurityOptions> options,
    ILogger<PermissionAuthorizationHandler> logger) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var httpContext = context.Resource as HttpContext;
        var endpoint = httpContext?.GetEndpoint()?.DisplayName ?? "(unknown)";

        if (!catalog.TryGet(requirement.Permission, out _))
        {
            Log.UnknownPermission(logger, endpoint, requirement.Permission);
            return;
        }

        var permissions = await requestPermissions.GetAsync(context.User, httpContext?.RequestAborted ?? CancellationToken.None);
        if (permissions.Has(requirement.Permission))
        {
            context.Succeed(requirement);
            return;
        }

        var subject = context.User.FindFirst(options.CurrentValue.SubjectClaimType)?.Value ?? "(anonymous)";
        Log.PermissionDenied(logger, requirement.Permission, subject, endpoint);
    }
}
