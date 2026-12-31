using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Agent;

/// <summary>What the program was started for: a run, or <c>configure</c>.</summary>
internal static partial class AgentCommand
{
    /// <returns>The exit code: 0 when it worked, 1 when it didn't, 2 when it isn't set up right.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextReader input, CancellationToken cancellationToken = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AgentCommand).FullName!);
        try
        {
            var options = services.GetRequiredService<IOptions<AgentOptions>>().Value;
            var server = services.GetRequiredService<IOptions<ServerOptions>>().Value;
            if (args is ["configure", ..])
            {
                return await ConfigureAsync(services.GetRequiredService<StateStore>(), server, input, logger, cancellationToken);
            }

            if (args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is { } unknown)
            {
                LogUnknownCommand(logger, unknown);
                return 2;
            }

            if (!options.DryRun)
            {
                services.GetRequiredService<StateDirectory>().Prepare();
                await Task.Delay(options.RandomDelay * RandomNumberGenerator.GetInt32(1000) / 1000, services.GetRequiredService<TimeProvider>(), cancellationToken);
            }

            return await services.GetRequiredService<AgentRun>().RunAsync(cancellationToken) ? 0 : 1;
        }
        catch (OptionsValidationException ex)
        {
            LogNotConfigured(logger, ex.Message);
            return 2;
        }
        catch (Exception ex)
        {
            // Top-level boundary: the scheduler starts the next run either way.
            LogFailed(logger, ex);
            return 1;
        }
    }

    /// <summary>The enrolment key comes from standard input: anyone on the computer can read a command line.</summary>
    private static async Task<int> ConfigureAsync(StateStore store, ServerOptions server, TextReader input, ILogger logger, CancellationToken cancellationToken)
    {
        var key = (await input.ReadLineAsync(cancellationToken))?.Trim('\uFEFF', ' ', '\t');
        if (key is { Length: > 0 } && !key.StartsWith("nk_", StringComparison.Ordinal))
        {
            LogNotAKey(logger);
            return 2;
        }

        await store.ConfigureAsync(server.Url!, key is { Length: > 0 } ? key : null, cancellationToken);
        LogConfigured(logger, server.Url!, key is { Length: > 0 });
        return 0;
    }

    [LoggerMessage(EventId = 420, Level = LogLevel.Information, Message = "Configured for {Server} (enrolment key given: {HasKey})")]
    private static partial void LogConfigured(ILogger logger, Uri server, bool hasKey);

    [LoggerMessage(EventId = 421, Level = LogLevel.Error, Message = "Give the enrolment key (nk_...) on standard input, or an empty line to keep the current one")]
    private static partial void LogNotAKey(ILogger logger);

    [LoggerMessage(EventId = 422, Level = LogLevel.Error, Message = "Unknown command {Command}. Use 'noetrum-agent' to report this device, or 'noetrum-agent configure'")]
    private static partial void LogUnknownCommand(ILogger logger, string command);

    [LoggerMessage(EventId = 423, Level = LogLevel.Error, Message = "The agent isn't set up: {Reason}")]
    private static partial void LogNotConfigured(ILogger logger, string reason);

    [LoggerMessage(EventId = 424, Level = LogLevel.Error, Message = "The run failed; the next one tries again")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
