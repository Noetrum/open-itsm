using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Noetrum.Client;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Agent;

internal static class AgentExtensions
{
    private const string HttpClientName = "Noetrum";

    public static void AddAgent(this HostApplicationBuilder builder, string[] args)
    {
        // Saved settings apply unless the environment or command line says otherwise.
        var agent = builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new AgentOptions();
        var directory = new StateDirectory(agent.StatePath);
        if (directory.IsSafeToRead())
        {
            builder.Configuration.AddJsonFile(directory.SettingsPath, optional: true, reloadOnChange: false);
            builder.Configuration.AddEnvironmentVariables();
            builder.Configuration.AddCommandLine(args);
        }

        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        if (OperatingSystem.IsWindows())
        {
            // A scheduled task has no console; the event log otherwise takes only warnings.
            builder.Logging.AddFilter<EventLogLoggerProvider>("Noetrum", LogLevel.Information);
        }

        var services = builder.Services;
        services.AddOptions<ServerOptions>().BindConfiguration(ServerOptions.SectionName)
            .Validate(o => o.IsValid(), "Noetrum:Url must be an https address. Set it with 'noetrum-agent configure --Noetrum:Url=https://...', and run the agent as an administrator, who can read it.");
        services.AddOptions<AgentOptions>().BindConfiguration(AgentOptions.SectionName)
            .Validate(o => o.IsValid(), "Agent:StatePath is required, and Agent:RandomDelay must be at most 4 hours.");
        services.AddOptions<TypeOptions>().BindConfiguration(TypeOptions.SectionName);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(directory);
        services.TryAddSingleton<StateStore>();
        services.TryAddSingleton<ILocalDevice, LocalDevice>();
        services.AddHttpClient(HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(NoetrumClientExtensions.NoRedirects)
            .ConfigureAdditionalHttpMessageHandlers((handlers, sp) =>
            {
                foreach (var handler in NoetrumClientFactory.CreateHandlers(ClientOptions(sp, string.Empty)))
                {
                    handlers.Add(handler);
                }
            });
        services.TryAddSingleton(sp => new NoetrumClients(key =>
            NoetrumClientFactory.Create(ClientOptions(sp, key), sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName))));
        services.TryAddSingleton<AgentRun>();
    }

    private static NoetrumClientOptions ClientOptions(IServiceProvider services, string key) => new()
    {
        BaseUrl = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServerOptions>>().Value.Url!,
        Token = _ => ValueTask.FromResult(key),
        TimeProvider = services.GetRequiredService<TimeProvider>(),

        // During a rollout many devices share the enrolment key's limit.
        MaxRetries = 5,
        MaxRetryDelay = TimeSpan.FromSeconds(90),
    };
}

/// <summary>Makes a client that signs in with the given key.</summary>
internal sealed record NoetrumClients(Func<string, NoetrumClient> For);
