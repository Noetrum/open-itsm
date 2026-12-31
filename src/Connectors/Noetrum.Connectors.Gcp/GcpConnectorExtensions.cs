using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Gcp;

internal static class GcpConnectorExtensions
{
    private const string ReadOnlyScope = "https://www.googleapis.com/auth/compute.readonly";

    public static IServiceCollection AddGcpConnector(this IServiceCollection services)
    {
        services.AddOptions<GcpOptions>().BindConfiguration(GcpOptions.SectionName)
            .Validate(o => o.IsValid(), "Gcp:Projects takes the ids of the projects to read, at least one. Gcp:InternalDns is Unknown, Zonal or Global, and Gcp:ServerType can't be empty.")
            .ValidateOnStart();

        // A credentials file, or the service account of the instance or container this runs on. Tokens are kept and renewed by the credential.
        services.TryAddSingleton<GcpTokenSource>(_ =>
        {
            ITokenAccess? credential = null;
            return async cancellationToken =>
            {
                credential ??= (await GoogleCredential.GetApplicationDefaultAsync(cancellationToken)).CreateScoped(ReadOnlyScope);
                return await credential.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken);
            };
        });
        services.TryAddSingleton<ComputeClient>();
        return services.AddInventorySync<GcpInventory>(ComputeClient.HttpClientName);
    }
}
