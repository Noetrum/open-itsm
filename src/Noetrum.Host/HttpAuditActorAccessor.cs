using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Persistence.Auditing;

namespace Noetrum.Host;

/// <summary>Attributes audited changes to the signed-in caller; background work outside a request is attributed to the system.</summary>
internal sealed class HttpAuditActorAccessor(IHttpContextAccessor httpContextAccessor, IOptionsMonitor<SecurityOptions> options) : IAuditActorAccessor
{
    public AuditActor Current
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                return AuditActor.System;
            }

            var settings = options.CurrentValue;
            var subject = user.FindFirst(settings.SubjectClaimType)?.Value ?? "unknown";
            var kind = ServicePrincipals.IsServicePrincipal(user, settings) ? AuditActorKind.Service : AuditActorKind.User;
            return new AuditActor(subject, kind);
        }
    }
}
