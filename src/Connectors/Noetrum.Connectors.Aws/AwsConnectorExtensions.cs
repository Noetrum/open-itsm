using Amazon.Runtime.Credentials;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Aws;

internal static class AwsConnectorExtensions
{
    public static IServiceCollection AddAwsConnector(this IServiceCollection services)
    {
        services.AddOptions<AwsOptions>().BindConfiguration(AwsOptions.SectionName)
            .Validate(o => o.IsValid(), "Aws:Roles takes ARNs of IAM roles, Aws:Regions and Aws:HomeRegion take region codes such as eu-west-1, and Aws:ServerType can't be empty.")
            .ValidateOnStart();

        // Environment variables, a profile, or the role of the container or instance this runs on.
        services.TryAddSingleton<AwsCredentialSource>(() => DefaultAWSCredentialsIdentityResolver.GetCredentials());
        services.TryAddSingleton<AwsClients>();
        return services.AddInventorySync<AwsInventory>(AwsClients.HttpClientName);
    }
}
