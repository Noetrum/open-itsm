using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Jamf;

internal static class JamfConnectorExtensions
{
    public static IServiceCollection AddJamfConnector(this IServiceCollection services)
    {
        services.AddOptions<JamfOptions>().BindConfiguration(JamfOptions.SectionName)
            .Validate(o => o.IsValid(), "Jamf:Url (https, without a path), Jamf:ClientId and Jamf:ClientSecret are required, and Jamf:ComputerType and Jamf:MobileType can't be empty.")
            .ValidateOnStart();
        services.TryAddSingleton<JamfClient>();
        return services.AddInventorySync<JamfInventory>(JamfClient.HttpClientName);
    }
}
