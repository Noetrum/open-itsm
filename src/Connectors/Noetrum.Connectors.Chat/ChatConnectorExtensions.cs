using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Chat;

internal static class ChatConnectorExtensions
{
    public static IServiceCollection AddChatConnector(this IServiceCollection services)
    {
        services.AddNoetrumClient();
        services.AddOptions<ChatOptions>().BindConfiguration(ChatOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ChatOptions>, ChatOptionsValidator>());

        services.AddHttpClient(ChatSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(NoetrumClientExtensions.NoRedirects)

            // The factory's request logging writes the address, and a webhook's address is its secret.
            .RemoveAllLoggers();

        services.TryAddSingleton<ChannelStateStore>();
        services.TryAddSingleton<ChatSender>();
        services.TryAddTransient<ChannelRelay>();
        services.AddHostedService<ChatWorker>();
        return services;
    }

    private sealed class ChatOptionsValidator : IValidateOptions<ChatOptions>
    {
        public ValidateOptionsResult Validate(string? name, ChatOptions options) =>
            options.FindError() is { } error ? ValidateOptionsResult.Fail(error) : ValidateOptionsResult.Success;
    }
}
