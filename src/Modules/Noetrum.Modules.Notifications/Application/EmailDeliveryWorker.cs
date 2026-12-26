using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.Notifications.Domain;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>
/// Sends queued emails with retries and gives up on those that keep failing. Due emails are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c> and leased, so several instances can share the queue. Also prunes old
/// notifications and emails.
/// </summary>
public sealed partial class EmailDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    IEmailSender sender,
    IOptionsMonitor<NotificationsOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailDeliveryWorker> logger) : BackgroundService
{
    private const int Parallelism = 4;
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.Email.RunWorker)
        {
            LogWorkerOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = 0;
            try
            {
                if (options.CurrentValue.Email.Enabled)
                {
                    sent = await DeliverBatchAsync(stoppingToken);
                }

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

            if (sent < options.CurrentValue.Email.BatchSize)
            {
                await Task.Delay(options.CurrentValue.Email.PollInterval, timeProvider, stoppingToken);
            }
        }
    }

    /// <summary>Claims and sends one batch of due emails. Returns how many were attempted.</summary>
    public async Task<int> DeliverBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue.Email;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var now = timeProvider.GetUtcNow();
        var lease = (settings.Smtp.Timeout * Math.Ceiling(settings.BatchSize / (double)Parallelism)) + TimeSpan.FromMinutes(1);

        List<EmailMessage> batch;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            batch = await db.Emails
                .FromSql($"""
                    SELECT * FROM notifications.emails
                    WHERE status = {(int)EmailStatus.Pending}
                      AND next_attempt_at <= {now}
                      AND (leased_until IS NULL OR leased_until <= {now})
                    ORDER BY next_attempt_at
                    LIMIT {settings.BatchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);
            foreach (var email in batch)
            {
                email.Lease(now + lease);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (batch.Count == 0)
        {
            return 0;
        }

        await Parallel.ForEachAsync(
            batch,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken },
            async (email, ct) => await SendAsync(email, settings, ct));

        await db.SaveChangesAsync(cancellationToken);
        return batch.Count;
    }

    private async Task SendAsync(EmailMessage email, EmailOptions settings, CancellationToken cancellationToken)
    {
        try
        {
            await sender.SendAsync(new OutgoingEmail(email.ToAddress, email.Subject, email.Body), cancellationToken);
            email.Sent(timeProvider.GetUtcNow());
            LogSent(logger, email.Id, email.RecipientId);
        }
        catch (EmailSendException ex)
        {
            var attempts = email.Attempts + 1;
            DateTimeOffset? retryAt = ex.IsPermanent || attempts >= settings.MaxAttempts ? null : timeProvider.GetUtcNow() + Backoff(attempts, settings);
            email.Failed(ex.Message, retryAt);
            if (retryAt is null)
            {
                LogGaveUp(logger, email.Id, email.RecipientId, attempts, ex.Message);
            }
            else
            {
                LogRetrying(logger, email.Id, attempts, retryAt.Value, ex.Message);
            }
        }
    }

    internal static TimeSpan Backoff(int attempts, EmailOptions settings)
    {
        var factor = Math.Pow(2, Math.Min(attempts - 1, 30));
        var delay = TimeSpan.FromTicks((long)Math.Min(settings.RetryBaseDelay.Ticks * factor, settings.RetryMaxDelay.Ticks));
        return delay < settings.RetryBaseDelay ? settings.RetryBaseDelay : delay;
    }

    /// <summary>Deletes notifications and finished emails past their retention.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var now = timeProvider.GetUtcNow();
        var emailCutoff = now - settings.Email.Retention;
        var notificationCutoff = now - settings.Retention;
        var emails = await db.Emails.Where(e => e.Status != EmailStatus.Pending && e.CreatedAt < emailCutoff).ExecuteDeleteAsync(cancellationToken);
        var notifications = await db.Notifications.Where(n => n.CreatedAt < notificationCutoff).ExecuteDeleteAsync(cancellationToken);
        if (emails + notifications > 0)
        {
            LogPruned(logger, notifications, emails);
        }

        return emails + notifications;
    }

    [LoggerMessage(EventId = 8100, Level = LogLevel.Information, Message = "Email delivery worker is off in this process (Notifications:Email:RunWorker)")]
    private static partial void LogWorkerOff(ILogger logger);

    [LoggerMessage(EventId = 8101, Level = LogLevel.Error, Message = "Email delivery poll failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 8102, Level = LogLevel.Information, Message = "Sent email {EmailId} to person {PersonId}")]
    private static partial void LogSent(ILogger logger, Guid emailId, Guid personId);

    [LoggerMessage(EventId = 8103, Level = LogLevel.Warning, Message = "Email {EmailId} failed (attempt {Attempts}); retrying at {RetryAt}: {Error}")]
    private static partial void LogRetrying(ILogger logger, Guid emailId, int attempts, DateTimeOffset retryAt, string error);

    [LoggerMessage(EventId = 8104, Level = LogLevel.Error, Message = "Gave up on email {EmailId} to person {PersonId} after {Attempts} attempts: {Error}")]
    private static partial void LogGaveUp(ILogger logger, Guid emailId, Guid personId, int attempts, string error);

    [LoggerMessage(EventId = 8105, Level = LogLevel.Information, Message = "Pruned {Notifications} notifications and {Emails} emails")]
    private static partial void LogPruned(ILogger logger, int notifications, int emails);
}
