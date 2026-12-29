using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Graph;

internal static class ConnectorExtensions
{
    /// <summary>What every connector from Microsoft Graph needs: both HTTP clients, the Noetrum address and key, and a worker that runs the sync on its interval.</summary>
    public static IServiceCollection AddGraphConnector<TSync, TOptions>(this IServiceCollection services)
        where TSync : class, IConnectorSync
        where TOptions : ScheduleOptions
    {
        services.AddNoetrumClient();
        services.AddHttpClient(GraphClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(NoetrumClientExtensions.NoRedirects);
        services.TryAddTransient<TSync>();
        services.TryAddTransient<IConnectorSync>(sp => sp.GetRequiredService<TSync>());
        services.AddHostedService<SyncWorker<TOptions>>();
        return services;
    }
}
