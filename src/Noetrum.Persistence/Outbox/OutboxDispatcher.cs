using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Persistence.Outbox;

/// <summary>
/// Delivers outbox messages to every <see cref="IOutboxHandler"/> that handles their type. Batches are
/// claimed with <c>FOR UPDATE SKIP LOCKED</c>, so several instances can dispatch without double work.
/// A message is processed only when all its handlers succeed; otherwise it is retried with backoff.
/// </summary>
public sealed partial class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private const int MaxErrorLength = 2000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.Enabled)
        {
            LogDisabled(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var dispatched = 0;
            try
            {
                dispatched = await DispatchBatchAsync(stoppingToken);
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

            // A full batch suggests more work is waiting; otherwise sleep until the next poll.
            if (dispatched < options.CurrentValue.BatchSize)
            {
                await Task.Delay(options.CurrentValue.PollInterval, timeProvider, stoppingToken);
            }
        }
    }

    /// <summary>Claims and dispatches one batch. Returns the number of messages attempted.</summary>
    public async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var handlers = scope.ServiceProvider.GetServices<IOutboxHandler>().ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var batch = await db.Set<OutboxMessage>()
            .FromSql($"""
                SELECT * FROM outbox.messages
                WHERE processed_at IS NULL
                  AND attempts < {settings.MaxAttempts}
                  AND (next_attempt_at IS NULL OR next_attempt_at <= {now})
                ORDER BY occurred_at
                LIMIT {settings.BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            ;

        foreach (var message in batch)
        {
            await DispatchAsync(message, handlers, settings, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return batch.Count;
    }

    private async Task DispatchAsync(OutboxMessage message, List<IOutboxHandler> handlers, OutboxOptions settings, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var handler in handlers.Where(h => h.CanHandle(message.Type)))
            {
                await handler.HandleAsync(message, cancellationToken);
            }

            message.MarkProcessed(timeProvider);
            LogDispatched(logger, message.Id, message.Type);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Isolate handler failures so one bad message can't block the batch; the error is stored and logged.
            var error = $"{ex.GetType().Name}: {ex.Message}";
            message.MarkFailed(error.Length > MaxErrorLength ? error[..MaxErrorLength] : error, timeProvider, settings.RetryBaseDelay, settings.RetryMaxDelay);
            if (message.Attempts >= settings.MaxAttempts)
            {
                LogDead(logger, ex, message.Id, message.Type, message.Attempts);
            }
            else
            {
                LogRetry(logger, ex, message.Id, message.Type, message.Attempts, message.NextAttemptAt);
            }
        }
    }

    [LoggerMessage(EventId = 2100, Level = LogLevel.Information, Message = "Outbox dispatcher disabled by configuration")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(EventId = 2101, Level = LogLevel.Debug, Message = "Dispatched outbox message {MessageId} ({EventType})")]
    private static partial void LogDispatched(ILogger logger, Guid messageId, string eventType);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({EventType}) failed attempt {Attempts}; retrying at {NextAttemptAt}")]
    private static partial void LogRetry(ILogger logger, Exception exception, Guid messageId, string eventType, int attempts, DateTimeOffset? nextAttemptAt);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Error, Message = "Outbox message {MessageId} ({EventType}) gave up after {Attempts} attempts")]
    private static partial void LogDead(ILogger logger, Exception exception, Guid messageId, string eventType, int attempts);

    [LoggerMessage(EventId = 2104, Level = LogLevel.Warning, Message = "Outbox poll failed; will retry")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
