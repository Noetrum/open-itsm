using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.EmailIntake.Data;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>
/// Polls each mailbox, processes unread messages oldest first and marks them read. A Postgres advisory lock per
/// mailbox keeps several instances from reading the same mailbox at once. Also prunes the processed-message log.
/// </summary>
public sealed partial class EmailIntakeWorker(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<EmailIntakeOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailIntakeWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.CurrentValue;
        if (!settings.RunWorker || !settings.Enabled)
        {
            LogWorkerOff(logger);
            return;
        }

        if (settings.SenderVerification.AllowUnverifiedSenders)
        {
            LogUnverifiedAllowed(logger);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollAsync(stoppingToken);
                if (timeProvider.GetUtcNow() - _lastPruned >= PruneInterval)
                {
                    await PruneAsync(stoppingToken);
                    _lastPruned = timeProvider.GetUtcNow();
                }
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

            await Task.Delay(options.CurrentValue.PollInterval, timeProvider, stoppingToken);
        }
    }

    /// <summary>Reads every mailbox once. Returns how many messages were processed.</summary>
    public async Task<int> PollAsync(CancellationToken cancellationToken)
    {
        var processed = 0;
        foreach (var mailbox in options.CurrentValue.Mailboxes)
        {
            processed += await PollMailboxAsync(mailbox, cancellationToken);
        }

        return processed;
    }

    private async Task<int> PollMailboxAsync(MailboxOptions mailbox, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailIntakeDbContext>();
        var client = scope.ServiceProvider.GetRequiredService<IMailboxClient>();
        var processor = scope.ServiceProvider.GetRequiredService<EmailIntakeProcessor>();

        // A session-level lock on a dedicated connection, held while this mailbox is read.
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync(cancellationToken);
        try
        {
            var lockKey = $"email_intake:{mailbox.Key}";
            if (!await TryLockAsync(connection, lockKey, cancellationToken))
            {
                LogBusy(logger, mailbox.Key);
                return 0;
            }

            try
            {
                var messages = await client.FetchUnreadAsync(mailbox, options.CurrentValue.BatchSize, cancellationToken);
                foreach (var message in messages)
                {
                    await processor.ProcessAsync(mailbox, message, cancellationToken);
                    await client.MarkReadAsync(mailbox, message.ProviderId, cancellationToken);
                }

                return messages.Count;
            }
            finally
            {
                await UnlockAsync(connection, lockKey, CancellationToken.None);
            }
        }
        finally
        {
            await connection.CloseAsync();
        }
    }

    private static async Task<bool> TryLockAsync(System.Data.Common.DbConnection connection, string key, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(hashtextextended(@key, 0))";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.Value = key;
        command.Parameters.Add(parameter);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static async Task UnlockAsync(System.Data.Common.DbConnection connection, string key, CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_unlock(hashtextextended(@key, 0))";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.Value = key;
        command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>Deletes processed-message records older than the retention period.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailIntakeDbContext>();
        var cutoff = timeProvider.GetUtcNow() - options.CurrentValue.Retention;
        var pruned = await db.Messages.Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
        if (pruned > 0)
        {
            LogPruned(logger, pruned);
        }

        return pruned;
    }

    [LoggerMessage(EventId = 9100, Level = LogLevel.Information, Message = "Email intake worker not running (disabled or RunWorker is false)")]
    private static partial void LogWorkerOff(ILogger logger);

    [LoggerMessage(EventId = 9101, Level = LogLevel.Warning, Message = "Email intake trusts unverified From addresses (AllowUnverifiedSenders): anyone can raise items as anyone. Use only for development")]
    private static partial void LogUnverifiedAllowed(ILogger logger);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Error, Message = "Email intake poll failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 9103, Level = LogLevel.Debug, Message = "Mailbox {MailboxKey} is being read by another instance")]
    private static partial void LogBusy(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 9104, Level = LogLevel.Information, Message = "Pruned {Count} processed email records")]
    private static partial void LogPruned(ILogger logger, int count);
}
