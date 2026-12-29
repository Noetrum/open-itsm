using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Jira;

/// <summary>Sends tickets and follows issues, each in its own loop, so trouble with one doesn't hold up the other.</summary>
internal sealed partial class JiraWorker(IServiceScopeFactory scopes, IOptions<JiraOptions> options, TimeProvider timeProvider, ILogger<JiraWorker> logger) : BackgroundService
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(15);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var offered = false;
        return Task.WhenAll(
            RunAsync("Sending tickets", options.Value.PollInterval, DeliverAsync, stoppingToken),
            RunAsync("Following issues", options.Value.StatusInterval, (relay, token) => relay.RefreshAsync(token), stoppingToken));

        async Task DeliverAsync(EscalationRelay relay, CancellationToken cancellationToken)
        {
            if (!offered)
            {
                await relay.OfferAsync(cancellationToken);
                offered = true;
            }

            await relay.DeliverAsync(cancellationToken);
        }
    }

    private async Task RunAsync(string job, TimeSpan interval, Func<EscalationRelay, CancellationToken, Task> run, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = interval;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await run(scope.ServiceProvider.GetRequiredService<EscalationRelay>(), stoppingToken);
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (JiraUnavailableException ex)
            {
                delay = RetryDelay(interval, ++failures, ex.RetryAfter);
                LogUnavailable(logger, job, ex.Message, delay);
            }
            catch (ProblemDetails ex) when (ex.ResponseStatusCode is 401 or 403)
            {
                delay = RetryDelay(interval, ++failures);
                LogNotAllowed(logger, job, ex.ResponseStatusCode, delay);
            }
            catch (Exception ex)
            {
                // Top-level boundary: one bad run mustn't end the process.
                delay = RetryDelay(interval, ++failures);
                LogFailed(logger, ex, job, delay);
            }

            await Task.Delay(delay, timeProvider, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Doubles with each failure up to a limit, but is never shorter than the interval or what Jira asked for.</summary>
    internal static TimeSpan RetryDelay(TimeSpan interval, int failures, TimeSpan? retryAfter = null)
    {
        var doubled = interval * Math.Pow(2, Math.Min(failures, 10));
        var limit = interval > MaxRetryDelay ? interval : MaxRetryDelay;
        var delay = doubled < limit ? doubled : limit;
        return retryAfter > delay ? (retryAfter.Value < TimeSpan.FromDays(1) ? retryAfter.Value : TimeSpan.FromDays(1)) : delay;
    }

    [LoggerMessage(EventId = 520, Level = LogLevel.Error, Message = "{Job} stopped: {Problem} Trying again in {Delay}")]
    private static partial void LogUnavailable(ILogger logger, string job, string problem, TimeSpan delay);

    [LoggerMessage(EventId = 521, Level = LogLevel.Error, Message = "{Job} failed; trying again in {Delay}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string job, TimeSpan delay);

    [LoggerMessage(EventId = 522, Level = LogLevel.Error, Message = "{Job} stopped: Noetrum answered {Status}. Check the API key, the client's allowed networks, and that it has escalations.deliver. Trying again in {Delay}")]
    private static partial void LogNotAllowed(ILogger logger, string job, int status, TimeSpan delay);
}
