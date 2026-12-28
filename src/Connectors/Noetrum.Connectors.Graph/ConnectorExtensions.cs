using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Client;

namespace Noetrum.Connectors.Graph;

internal static class ConnectorExtensions
{
    public const string NoetrumHttpClient = "Noetrum";

    /// <summary>What every connector from Microsoft Graph needs: both HTTP clients, the Noetrum address and key, and a worker that runs the sync on its interval.</summary>
    public static IServiceCollection AddGraphConnector<TSync, TOptions>(this IServiceCollection services)
        where TSync : class, IConnectorSync
        where TOptions : ScheduleOptions
    {
        services.AddOptions<NoetrumOptions>().BindConfiguration(NoetrumOptions.SectionName)
            .Validate(o => o.IsValid(), "Noetrum:Url must be an https address (http only with Noetrum:AllowInsecureHttp) and Noetrum:ApiKey is required.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(GraphClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(NoRedirects);
        services.AddHttpClient(NoetrumHttpClient)
            .ConfigurePrimaryHttpMessageHandler(NoRedirects)
            .ConfigureAdditionalHttpMessageHandlers((handlers, sp) =>
            {
                foreach (var handler in NoetrumClientFactory.CreateHandlers(ClientOptions(sp)))
                {
                    handlers.Add(handler);
                }
            });

        services.TryAddTransient(sp => NoetrumClientFactory.Create(ClientOptions(sp), sp.GetRequiredService<IHttpClientFactory>().CreateClient(NoetrumHttpClient)));
        services.TryAddTransient<TSync>();
        services.TryAddTransient<IConnectorSync>(sp => sp.GetRequiredService<TSync>());
        services.AddHostedService<SyncWorker<TOptions>>();
        return services;
    }

    // Both clients send credentials, which mustn't follow a redirect elsewhere.
    private static SocketsHttpHandler NoRedirects() => new() { AllowAutoRedirect = false };

    private static NoetrumClientOptions ClientOptions(IServiceProvider services)
    {
        var options = services.GetRequiredService<IOptions<NoetrumOptions>>().Value;
        return new NoetrumClientOptions
        {
            BaseUrl = options.Url!,
            Token = _ => ValueTask.FromResult(options.ApiKey),
            TimeProvider = services.GetRequiredService<TimeProvider>(),

            // A large sync can use up the client's requests for the minute; waiting for the next one is fine here.
            MaxRetries = 5,
            MaxRetryDelay = TimeSpan.FromSeconds(90),
        };
    }
}
