using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Jira;

internal static class JiraConnectorExtensions
{
    public static IServiceCollection AddJiraConnector(this IServiceCollection services)
    {
        services.AddNoetrumClient();
        services.AddOptions<JiraOptions>().BindConfiguration(JiraOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<JiraOptions>, JiraOptionsValidator>());
        services.AddHttpClient(JiraClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(NoetrumClientExtensions.NoRedirects);

        services.TryAddSingleton<JiraClient>();
        services.TryAddSingleton<UnreportedIssues>();
        services.TryAddTransient<EscalationRelay>();
        services.AddHostedService<JiraWorker>();
        return services;
    }

    private sealed class JiraOptionsValidator : IValidateOptions<JiraOptions>
    {
        public ValidateOptionsResult Validate(string? name, JiraOptions options) =>
            options.FindError() is { } error ? ValidateOptionsResult.Fail(error) : ValidateOptionsResult.Success;
    }
}
