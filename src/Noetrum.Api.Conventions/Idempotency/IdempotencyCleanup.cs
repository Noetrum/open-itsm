using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Noetrum.Api.Conventions.Idempotency;

/// <summary>Deletes expired idempotency keys hourly. Expired keys are already ignored; this only reclaims space.</summary>
internal sealed partial class IdempotencyCleanup(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<IdempotencyCleanup> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, timeProvider, stoppingToken);
            try
            {
                await DeleteExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Top-level loop of a background service: log and try again next hour.
                LogFailed(logger, ex);
            }
        }
    }

    internal async Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>();
        var now = timeProvider.GetUtcNow();
        var deleted = await db.Records.Where(r => r.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        LogCleaned(logger, deleted);
        return deleted;
    }

    [LoggerMessage(EventId = 7010, Level = LogLevel.Debug, Message = "Deleted {Count} expired idempotency keys")]
    private static partial void LogCleaned(ILogger logger, int count);

    [LoggerMessage(EventId = 7011, Level = LogLevel.Warning, Message = "Idempotency key cleanup failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
