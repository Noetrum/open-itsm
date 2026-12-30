using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Entra;

internal static class EntraConnectorExtensions
{
    public static IServiceCollection AddEntraConnector(this IServiceCollection services)
    {
        services.AddOptions<EntraOptions>().BindConfiguration(TenantOptions.SectionName)
            .Validate(o => o.IsValid(), "Entra:TenantId (a GUID), Entra:ClientId and Entra:ClientSecret are required; Entra:GroupId must be a GUID; URLs must be https and end in /.")
            .ValidateOnStart();
        services.AddOptions<SyncOptions>().BindConfiguration(ScheduleOptions.SectionName)
            .Validate(o => o.IsValid(), "Sync:Interval must be between 5 minutes and 1 day, and Sync:MaxDeactivationPercent between 0 and 100.")
            .ValidateOnStart();

        services.TryAddSingleton<GraphDirectoryClient>();
        return services.AddGraphConnector<DirectorySync, SyncOptions>();
    }
}
