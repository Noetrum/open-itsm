using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Entra;

/// <summary>Runs a sync at startup and then on the interval. A failed run is logged and tried again sooner.</summary>
internal sealed partial class SyncWorker(IServiceScopeFactory scopes, IOptions<SyncOptions> options, TimeProvider timeProvider, ILogger<SyncWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.Value.Interval;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DirectorySync>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Top-level boundary: one bad run mustn't end the process.
                LogRunFailed(logger, RetryDelay, ex);
                delay = RetryDelay;
            }

            await Task.Delay(delay, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(EventId = 120, Level = LogLevel.Error, Message = "Sync failed; trying again in {Delay}")]
    private static partial void LogRunFailed(ILogger logger, TimeSpan delay, Exception exception);
}
