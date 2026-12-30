using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Intune;

internal static class IntuneConnectorExtensions
{
    public static IServiceCollection AddIntuneConnector(this IServiceCollection services)
    {
        services.AddOptions<TenantOptions>().BindConfiguration(TenantOptions.SectionName)
            .Validate(o => o.IsValid(), "Entra:TenantId (a GUID), Entra:ClientId and Entra:ClientSecret are required; URLs must be https and end in /.")
            .ValidateOnStart();
        services.AddOptions<IntuneOptions>().BindConfiguration(IntuneOptions.SectionName)
            .Validate(o => o.IsValid(), "Intune:ComputerType and Intune:MobileType can't be empty.")
            .ValidateOnStart();
        services.AddOptions<SyncOptions>().BindConfiguration(ScheduleOptions.SectionName)
            .Validate(o => o.IsValid(), "Sync:Interval must be between 5 minutes and 1 day, Sync:MissingDevices Keep, Inactive or Retired, and Sync:MaxMissingPercent between 0 and 100.")
            .ValidateOnStart();

        services.TryAddSingleton<GraphDeviceClient>();
        return services.AddGraphConnector<DeviceSync, SyncOptions>();
    }
}
