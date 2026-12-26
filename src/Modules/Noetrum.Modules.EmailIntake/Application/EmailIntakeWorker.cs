using System.Collections.Concurrent;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.EmailIntake.Data;
using Npgsql;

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
    /// <summary>Polls a message may fail in before it's set aside (recorded as Failed and marked read).</summary>
    internal const int MaxAttempts = 3;

    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<(string Mailbox, string Message), int> _failures = new();
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.CurrentValue;

        // Enabled is checked on every poll, so intake can be switched off (or on) without a restart.
        if (!settings.RunWorker)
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

    /// <summary>Reads every mailbox once, unless intake is off. Returns how many messages were handled.</summary>
    public async Task<int> PollAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return 0;
        }

        var processed = 0;
        foreach (var mailbox in settings.Mailboxes)
        {
            try
            {
                processed += await PollMailboxAsync(mailbox, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // One mailbox failing (Graph refusing access, the database briefly down) mustn't stop the others.
                LogMailboxFailed(logger, ex, mailbox.Key);
            }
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
                var handled = 0;
                foreach (var message in messages)
                {
                    if (!await TryProcessAsync(processor, mailbox, message, cancellationToken))
                    {
                        continue;
                    }

                    await client.MarkReadAsync(mailbox, message.ProviderId, cancellationToken);
                    handled++;
                }

                return handled;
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

    /// <summary>
    /// Processes one message. A message that keeps failing is left unread for a few polls, then recorded as Failed so
    /// it's marked read and can't block the mailbox. Database outages abort the poll instead, so no mail is set aside
    /// just because the database was down. Returns whether the message can be marked read.
    /// </summary>
    private async Task<bool> TryProcessAsync(EmailIntakeProcessor processor, MailboxOptions mailbox, MailboxMessage message, CancellationToken cancellationToken)
    {
        var key = (mailbox.Key, message.ProviderId);
        try
        {
            await processor.ProcessAsync(mailbox, message, cancellationToken);
            _failures.TryRemove(key, out _);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !IsTransient(ex))
        {
            // Per-message boundary: anything about this one message (malformed content, a bug) is isolated to it.
            var attempts = _failures.AddOrUpdate(key, 1, (_, n) => n + 1);
            LogMessageFailed(logger, ex, mailbox.Key, attempts, MaxAttempts);
            if (attempts < MaxAttempts)
            {
                return false;
            }
        }

        await processor.RecordFailureAsync(mailbox, message, cancellationToken);
        _failures.TryRemove(key, out _);
        if (_failures.Count > 10_000)
        {
            // Entries for messages deleted from the mailbox meanwhile; dropping them only resets their counts.
            _failures.Clear();
        }

        return true;
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        NpgsqlException { IsTransient: true } or TimeoutException => true,
        DbUpdateException { InnerException: { } inner } => IsTransient(inner),
        InvalidOperationException { InnerException: { } inner } => IsTransient(inner),
        _ => false,
    };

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

    [LoggerMessage(EventId = 11100, Level = LogLevel.Information, Message = "Email intake worker not running (disabled or RunWorker is false)")]
    private static partial void LogWorkerOff(ILogger logger);

    [LoggerMessage(EventId = 11101, Level = LogLevel.Warning, Message = "Email intake trusts unverified From addresses (AllowUnverifiedSenders): anyone can raise items as anyone. Use only for development")]
    private static partial void LogUnverifiedAllowed(ILogger logger);

    [LoggerMessage(EventId = 11102, Level = LogLevel.Error, Message = "Email intake poll failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 11103, Level = LogLevel.Debug, Message = "Mailbox {MailboxKey} is being read by another instance")]
    private static partial void LogBusy(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 11104, Level = LogLevel.Information, Message = "Pruned {Count} processed email records")]
    private static partial void LogPruned(ILogger logger, int count);

    [LoggerMessage(EventId = 11105, Level = LogLevel.Error, Message = "Reading mailbox {MailboxKey} failed; other mailboxes continue")]
    private static partial void LogMailboxFailed(ILogger logger, Exception exception, string mailboxKey);

    [LoggerMessage(EventId = 11106, Level = LogLevel.Error, Message = "Processing a message from mailbox {MailboxKey} failed (attempt {Attempt} of {MaxAttempts})")]
    private static partial void LogMessageFailed(ILogger logger, Exception exception, string mailboxKey, int attempt, int maxAttempts);
}
