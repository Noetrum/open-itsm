using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.VMware;

internal static class VMwareConnectorExtensions
{
    public static IServiceCollection AddVMwareConnector(this IServiceCollection services)
    {
        services.AddOptions<VMwareOptions>().BindConfiguration(VMwareOptions.SectionName)
            .Validate(o => o.IsValid(), "VMware:Url (https, without a path), VMware:UserName (without a colon) and VMware:Password are required, and VMware:ServerType and VMware:HostType can't be empty.")
            .ValidateOnStart();
        services.TryAddSingleton<VCenterClient>();
        return services.AddInventorySync<VCenterInventory>(VCenterClient.HttpClientName);
    }
}
