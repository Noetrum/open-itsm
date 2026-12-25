using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Authorization;
using Noetrum.Persistence;

namespace Noetrum.Modules.Audit;

public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services, IConfiguration configuration) =>
        // Order 0: the audit table must exist before any other module migrates and starts writing entries.
        services.AddModuleDbContext<AuditDbContext>(configuration, AuditDbContext.SchemaName, migrationOrder: 0);

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/audit", AuditEndpoints.Query)
            .WithName("QueryAudit")
            .WithTags("Audit")
            .WithSummary("Search the audit log, newest first.")
            .RequirePermission(CorePermissions.AuditRead);

        return api;
    }
}
