using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Azure;

internal static class AzureConnectorExtensions
{
    public static IServiceCollection AddAzureConnector(this IServiceCollection services)
    {
        services.AddOptions<AzureOptions>().BindConfiguration(AzureOptions.SectionName)
            .Validate(o => o.IsValid(), "Azure:TenantId (a GUID), Azure:ClientId and Azure:ClientSecret are required; Azure:Subscriptions takes ids (GUIDs), Azure:ServerType can't be empty, and URLs must be https without a path.")
            .ValidateOnStart();
        services.TryAddSingleton<ResourceGraphClient>();
        return services.AddInventorySync<AzureInventory>(ResourceGraphClient.HttpClientName);
    }
}
