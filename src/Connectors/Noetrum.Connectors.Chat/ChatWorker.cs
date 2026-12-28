using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Chat;

/// <summary>Keeps every channel up to date. Each has its own loop, so one that's down doesn't hold up the others.</summary>
internal sealed partial class ChatWorker(IServiceScopeFactory scopes, IOptions<ChatOptions> options, TimeProvider timeProvider, ILogger<ChatWorker> logger) : BackgroundService
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(15);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(options.Value.Channels.Select(c => RunAsync(c, stoppingToken)));

    private async Task RunAsync(ChannelOptions channel, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.Value.PollInterval;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ChannelRelay>().RunAsync(channel, stoppingToken);
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (ChatUnavailableException ex)
            {
                delay = RetryDelay(++failures);
                LogUnavailable(logger, channel.Name, ex.Message, delay);
            }
            catch (ProblemDetails ex) when (ex.ResponseStatusCode is 401 or 403)
            {
                delay = RetryDelay(++failures);
                LogNotAllowed(logger, channel.Name, ex.ResponseStatusCode, delay);
            }
            catch (Exception ex)
            {
                // Top-level boundary: one bad run mustn't end the process.
                delay = RetryDelay(++failures);
                LogFailed(logger, ex, channel.Name, delay);
            }

            await Task.Delay(delay, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private TimeSpan RetryDelay(int failures)
    {
        var delay = options.Value.PollInterval * Math.Pow(2, Math.Min(failures, 10));
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }

    [LoggerMessage(EventId = 320, Level = LogLevel.Error, Message = "Can't post to {Channel}: {Problem} Trying again in {Delay}")]
    private static partial void LogUnavailable(ILogger logger, string channel, string problem, TimeSpan delay);

    [LoggerMessage(EventId = 321, Level = LogLevel.Error, Message = "Reading events for {Channel} failed; trying again in {Delay}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string channel, TimeSpan delay);

    [LoggerMessage(EventId = 322, Level = LogLevel.Error, Message = "Noetrum refused to give the news for {Channel} ({Status}). Check the API key, the client's allowed networks, and that it has events.read and workitems.read. Trying again in {Delay}")]
    private static partial void LogNotAllowed(ILogger logger, string channel, int status, TimeSpan delay);
}
