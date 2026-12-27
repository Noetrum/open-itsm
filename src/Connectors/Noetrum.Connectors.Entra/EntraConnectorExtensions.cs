using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Client;

namespace Noetrum.Connectors.Entra;

internal static class EntraConnectorExtensions
{
    public const string NoetrumHttpClient = "Noetrum";

    public static IServiceCollection AddEntraConnector(this IServiceCollection services)
    {
        services.AddOptions<NoetrumOptions>().BindConfiguration(NoetrumOptions.SectionName)
            .Validate(o => o.IsValid(), "Noetrum:Url must be an https address (http only with Noetrum:AllowInsecureHttp) and Noetrum:ApiKey is required.")
            .ValidateOnStart();
        services.AddOptions<EntraOptions>().BindConfiguration(EntraOptions.SectionName)
            .Validate(o => o.IsValid(), "Entra:TenantId (a GUID), Entra:ClientId and Entra:ClientSecret are required; Entra:GroupId must be a GUID; URLs must be https and end in /.")
            .ValidateOnStart();
        services.AddOptions<SyncOptions>().BindConfiguration(SyncOptions.SectionName)
            .Validate(o => o.IsValid(), "Sync:Interval must be between 5 minutes and 1 day, and Sync:MaxDeactivationPercent between 0 and 100.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(GraphDirectoryClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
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
        services.TryAddSingleton<GraphDirectoryClient>();
        services.TryAddTransient<DirectorySync>();
        services.AddHostedService<SyncWorker>();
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
