using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Sends queued webhook deliveries with retries (exponential backoff) and dead-letters those that keep failing.
/// Due deliveries are claimed with <c>FOR UPDATE SKIP LOCKED</c> and leased, then sent outside the transaction,
/// so several instances can share the work and a crashed one's deliveries are picked up when the lease ends.
/// Also prunes events and deliveries past the retention period.
/// </summary>
public sealed partial class WebhookDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    WebhookSecretProtector protector,
    IOptionsMonitor<IntegrationsOptions> options,
    TimeProvider timeProvider,
    ILogger<WebhookDeliveryWorker> logger) : BackgroundService
{
    public const string HttpClientName = "noetrum-webhooks";
    private const int Parallelism = 8;
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.Webhooks.Enabled)
        {
            LogDisabled(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = 0;
            try
            {
                sent = await DeliverBatchAsync(stoppingToken);
                if (timeProvider.GetUtcNow() - _lastPruned >= PruneInterval)
                {
                    await PruneAsync(stoppingToken);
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

            if (sent < options.CurrentValue.Webhooks.BatchSize)
            {
                await Task.Delay(options.CurrentValue.Webhooks.PollInterval, timeProvider, stoppingToken);
            }
        }
    }

    /// <summary>Claims and sends one batch of due deliveries. Returns how many were attempted.</summary>
    public async Task<int> DeliverBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>();
        var now = timeProvider.GetUtcNow();
        var lease = (settings.Webhooks.Timeout * Math.Ceiling(settings.Webhooks.BatchSize / (double)Parallelism)) + TimeSpan.FromMinutes(1);

        List<WebhookDelivery> batch;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            batch = await db.WebhookDeliveries
                .FromSql($"""
                    SELECT * FROM integrations.webhook_deliveries
                    WHERE status = {(int)WebhookDeliveryStatus.Pending}
                      AND next_attempt_at <= {now}
                      AND (leased_until IS NULL OR leased_until <= {now})
                    ORDER BY next_attempt_at
                    LIMIT {settings.Webhooks.BatchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);
            foreach (var delivery in batch)
            {
                delivery.Lease(now + lease);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (batch.Count == 0)
        {
            return 0;
        }

        var subscriptionIds = batch.Select(d => d.SubscriptionId).Distinct().ToList();
        var targets = await db.Webhooks.AsNoTracking()
            .Where(w => subscriptionIds.Contains(w.Id))
            .Join(db.Clients, w => w.IntegrationClientId, c => c.Id, (w, c) => new Target(
                w.Id, w.Url, w.Secret, w.IsEnabled && c.IsEnabled && c.Permissions.Contains(CorePermissions.EventsRead), w.EventTypes, c.Permissions))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var eventIds = batch.Select(d => d.EventId).Distinct().ToList();
        var events = await db.Events.AsNoTracking().Where(e => eventIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);

        await Parallel.ForEachAsync(
            batch,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken },
            async (delivery, ct) => await SendAsync(delivery, targets.GetValueOrDefault(delivery.SubscriptionId), events.GetValueOrDefault(delivery.EventId), settings, ct));

        await db.SaveChangesAsync(cancellationToken);
        return batch.Count;
    }

    private async Task SendAsync(WebhookDelivery delivery, Target? target, PublishedEvent? evt, IntegrationsOptions settings, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (target is null || evt is null || !target.Entitled || !target.EventTypes.Contains(delivery.EventType)
            || !PublicEvents.MayReceive(delivery.EventType, target.ClientPermissions))
        {
            // Stop retrying: the webhook was disabled, deleted or unsubscribed from the event type, or its client lost access to events.
            delivery.Abandon("Not sent: the webhook is disabled or no longer subscribed to this event type, or its client is disabled or no longer holds events.read (or the permission this event type needs).", now);
            LogAbandoned(logger, delivery.Id, delivery.SubscriptionId);
            return;
        }

        string secret;
        try
        {
            secret = protector.Unprotect(target.Id, target.Secret);
        }
        catch (CryptographicException ex)
        {
            // Never send unsigned. Retrying leaves time to restore the key; the other webhooks in the batch still go out.
            LogSecretUnreadable(logger, ex, target.Id);
            RecordFailure(delivery, evt.Type, new Uri(target.Url).Host, status: null, "Not sent: the signing secret can't be decrypted on the server.", settings.Webhooks);
            return;
        }

        var body = PublicEvents.ToCloudEvent(evt, settings.Events.Source).ToJsonString();
        var timestamp = now.ToUnixTimeSeconds();
        var messageId = delivery.Id.ToString("D");
        using var request = new HttpRequestMessage(HttpMethod.Post, target.Url)
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/cloudevents+json")),
        };
        request.Headers.Add("webhook-id", messageId);
        request.Headers.Add("webhook-timestamp", timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("webhook-signature", WebhookSignatures.Sign(secret, messageId, timestamp, body));

        int? status = null;
        string error;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(settings.Webhooks.Timeout);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                delivery.Succeeded(status.Value, timeProvider.GetUtcNow());
                LogDelivered(logger, delivery.Id, evt.Type, request.RequestUri?.Host, status.Value);
                return;
            }

            error = $"The receiver answered HTTP {status}.";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            error = $"No response within {settings.Webhooks.Timeout.TotalSeconds:0} seconds.";
        }
        catch (HttpRequestException ex)
        {
            error = $"Couldn't connect: {ex.Message}";
        }

        RecordFailure(delivery, evt.Type, request.RequestUri?.Host, status, error, settings.Webhooks);
    }

    private void RecordFailure(WebhookDelivery delivery, string eventType, string? host, int? status, string error, WebhookOptions settings)
    {
        // 410 Gone means the receiver has been retired on purpose: don't keep knocking.
        var attempts = delivery.Attempts + 1;
        var permanent = status == (int)HttpStatusCode.Gone || attempts >= settings.MaxAttempts;
        DateTimeOffset? retryAt = permanent ? null : timeProvider.GetUtcNow() + Backoff(attempts, settings);
        delivery.Failed(status, error, timeProvider.GetUtcNow(), retryAt);
        if (retryAt is null)
        {
            LogDeadLettered(logger, delivery.Id, eventType, host, attempts, error);
        }
        else
        {
            LogRetrying(logger, delivery.Id, eventType, host, attempts, retryAt.Value, error);
        }
    }

    /// <summary>Base delay doubled per attempt, capped.</summary>
    internal static TimeSpan Backoff(int attempts, WebhookOptions settings)
    {
        var factor = Math.Pow(2, Math.Min(attempts - 1, 30));
        var delay = TimeSpan.FromTicks((long)Math.Min(settings.RetryBaseDelay.Ticks * factor, settings.RetryMaxDelay.Ticks));
        return delay < settings.RetryBaseDelay ? settings.RetryBaseDelay : delay;
    }

    /// <summary>Deletes events (and so their deliveries) older than the retention period.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        _lastPruned = timeProvider.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntegrationsDbContext>();
        var cutoff = _lastPruned - options.CurrentValue.Events.Retention;
        var deleted = await db.Events.Where(e => e.RecordedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
        if (deleted > 0)
        {
            LogPruned(logger, deleted, cutoff);
        }

        return deleted;
    }

    /// <summary>
    /// Connects only to addresses <see cref="WebhookTargets"/> allows, checked after DNS resolution and for the
    /// address actually used, so a hostname can't be pointed at an internal service.
    /// </summary>
    internal static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, IReadOnlyList<IPNetwork> allowedPrivateNetworks, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken);
        var allowed = addresses.Where(a => WebhookTargets.IsAllowed(a, allowedPrivateNetworks)).ToList();
        if (allowed.Count == 0)
        {
            throw new HttpRequestException($"{host} resolves only to private or reserved addresses, which webhooks may not reach.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync([.. allowed], context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private sealed record Target(Guid Id, string Url, string Secret, bool Entitled, List<string> EventTypes, List<string> ClientPermissions);

    [LoggerMessage(EventId = 7110, Level = LogLevel.Information, Message = "Webhook delivery worker disabled by configuration")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(EventId = 7111, Level = LogLevel.Debug, Message = "Delivered webhook {DeliveryId} ({EventType}) to {Host}: HTTP {StatusCode}")]
    private static partial void LogDelivered(ILogger logger, Guid deliveryId, string eventType, string? host, int statusCode);

    [LoggerMessage(EventId = 7112, Level = LogLevel.Warning, Message = "Webhook {DeliveryId} ({EventType}) to {Host} failed attempt {Attempts}; retrying at {RetryAt}: {Error}")]
    private static partial void LogRetrying(ILogger logger, Guid deliveryId, string eventType, string? host, int attempts, DateTimeOffset retryAt, string error);

    [LoggerMessage(EventId = 7113, Level = LogLevel.Error, Message = "Webhook {DeliveryId} ({EventType}) to {Host} dead-lettered after {Attempts} attempts: {Error}")]
    private static partial void LogDeadLettered(ILogger logger, Guid deliveryId, string eventType, string? host, int attempts, string error);

    [LoggerMessage(EventId = 7114, Level = LogLevel.Information, Message = "Webhook {DeliveryId} for subscription {WebhookId} not sent: the webhook or its client is no longer entitled")]
    private static partial void LogAbandoned(ILogger logger, Guid deliveryId, Guid webhookId);

    [LoggerMessage(EventId = 7115, Level = LogLevel.Warning, Message = "Webhook delivery poll failed; will retry")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 7117, Level = LogLevel.Error, Message = "The secret of webhook {WebhookId} can't be decrypted, so nothing was sent. Restore the key it was encrypted with, or rotate the secret")]
    private static partial void LogSecretUnreadable(ILogger logger, Exception exception, Guid webhookId);

    [LoggerMessage(EventId = 7116, Level = LogLevel.Information, Message = "Pruned {Count} events recorded before {Cutoff}")]
    private static partial void LogPruned(ILogger logger, int count, DateTimeOffset cutoff);
}
