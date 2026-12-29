using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Once at startup, encrypts webhook secrets stored before a key was set, and re-encrypts those under a previous
/// key. Safe to run on several instances: each row changes only if it still holds the value that was read.
/// </summary>
public sealed partial class WebhookSecretEncryptionWorker(
    IServiceScopeFactory scopeFactory,
    WebhookSecretProtector protector,
    TimeProvider timeProvider,
    ILogger<WebhookSecretEncryptionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!protector.HasKey)
        {
            LogNoKey(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EncryptAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Top-level loop of a background service: the database may be unavailable, or not migrated yet.
                LogFailed(logger, ex, RetryDelay);
            }

            await Task.Delay(RetryDelay, timeProvider, stoppingToken);
        }
    }

    /// <summary>Returns how many secrets were encrypted with the current key.</summary>
    public async Task<int> EncryptAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>();
        var webhooks = await db.Webhooks.AsNoTracking().Select(w => new { w.Id, w.Secret }).ToListAsync(cancellationToken);

        var encrypted = 0;
        foreach (var webhook in webhooks.Where(w => !protector.IsCurrent(w.Secret)))
        {
            string secret;
            try
            {
                secret = protector.Unprotect(webhook.Id, webhook.Secret);
            }
            catch (CryptographicException ex)
            {
                LogUnreadable(logger, ex, webhook.Id);
                continue;
            }

            var replacement = protector.Protect(webhook.Id, secret);
            encrypted += await db.Webhooks
                .Where(w => w.Id == webhook.Id && w.Secret == webhook.Secret)
                .ExecuteUpdateAsync(set => set.SetProperty(w => w.Secret, replacement), cancellationToken);
        }

        LogDone(logger, encrypted, webhooks.Count);
        return encrypted;
    }

    [LoggerMessage(EventId = 7060, Level = LogLevel.Warning, Message = "Integrations:Webhooks:SecretKey isn't set: webhooks can't be created or get a new secret, and any existing plain secrets stay unencrypted")]
    private static partial void LogNoKey(ILogger logger);

    [LoggerMessage(EventId = 7061, Level = LogLevel.Information, Message = "Encrypted {Count} of {Total} webhook secrets with the current key")]
    private static partial void LogDone(ILogger logger, int count, int total);

    [LoggerMessage(EventId = 7062, Level = LogLevel.Error, Message = "The secret of webhook {WebhookId} can't be decrypted. Restore the key it was encrypted with, or rotate the secret")]
    private static partial void LogUnreadable(ILogger logger, Exception exception, Guid webhookId);

    [LoggerMessage(EventId = 7063, Level = LogLevel.Error, Message = "Encrypting stored webhook secrets failed; trying again in {RetryDelay}")]
    private static partial void LogFailed(ILogger logger, Exception exception, TimeSpan retryDelay);
}
