using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Client;

namespace Noetrum.Connectors.Core;

internal static class NoetrumClientExtensions
{
    public const string HttpClientName = "Noetrum";

    /// <summary>The Noetrum address and key from configuration, and a client that uses them.</summary>
    public static IServiceCollection AddNoetrumClient(this IServiceCollection services)
    {
        services.AddOptions<NoetrumOptions>().BindConfiguration(NoetrumOptions.SectionName)
            .Validate(o => o.IsValid(), "Noetrum:Url must be an https address (http only with Noetrum:AllowInsecureHttp) and Noetrum:ApiKey is required.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(NoRedirects)
            .ConfigureAdditionalHttpMessageHandlers((handlers, sp) =>
            {
                foreach (var handler in NoetrumClientFactory.CreateHandlers(ClientOptions(sp)))
                {
                    handlers.Add(handler);
                }
            });

        services.TryAddTransient(sp => NoetrumClientFactory.Create(ClientOptions(sp), sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName)));
        return services;
    }

    /// <summary>For clients that send credentials, which mustn't follow a redirect elsewhere.</summary>
    public static SocketsHttpHandler NoRedirects() => new() { AllowAutoRedirect = false };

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
