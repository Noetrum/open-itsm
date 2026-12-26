using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Modules.Automation.Application;

/// <summary>Polls for scheduled rules that are due and runs them (see <see cref="ScheduledRuleRunner"/>).</summary>
internal sealed partial class AutomationScheduler(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<AutomationOptions> options,
    TimeProvider timeProvider,
    ILogger<AutomationScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.RunScheduler)
        {
            LogSchedulerOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ScheduledRuleRunner>().RunDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Top-level loop of a background service: log and keep polling (e.g. database briefly unavailable).
                LogPollFailed(logger, ex);
            }

            await Task.Delay(options.CurrentValue.SchedulerPollInterval, timeProvider, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 5210, Level = LogLevel.Information, Message = "Automation scheduler is off in this process (Automation:RunScheduler)")]
    private static partial void LogSchedulerOff(ILogger logger);

    [LoggerMessage(EventId = 5211, Level = LogLevel.Error, Message = "Running scheduled automation rules failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
