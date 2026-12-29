using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Manages webhook subscriptions and their delivery log. A webhook belongs to an integration client and only
/// receives events while that client is enabled and holds <c>events.read</c>, so creating one never widens
/// what the client can see. Integrations can't manage their own webhooks.
/// </summary>
public sealed class WebhookService(
    IntegrationsDbContext db,
    JsonLogicEvaluator evaluator,
    WebhookSecretProtector protector,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<SecurityOptions> securityOptions,
    IOptionsMonitor<IntegrationsOptions> options,
    TimeProvider timeProvider,
    ILogger<WebhookService> logger)
{
    public const int MaxWebhooksPerClient = 25;
    public const int MaxConditionLength = 8000;
    public const int MaxDeliveriesPage = 200;

    public async Task<IReadOnlyList<WebhookDto>> ListAsync(string? clientId, CancellationToken cancellationToken)
    {
        var query = Query();
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _))
            {
                return [];
            }

            query = query.Where(x => x.ClientId == normalized);
        }

        var rows = await query.OrderBy(x => x.ClientId).ThenBy(x => x.Webhook.Name).ToListAsync(cancellationToken);
        return [.. rows.Select(x => ToDto(x.Webhook, x.ClientId))];
    }

    public async Task<Versioned<WebhookDto>?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await Query().SingleOrDefaultAsync(x => x.Webhook.Id == id, cancellationToken) is { } row
            ? new Versioned<WebhookDto>(ToDto(row.Webhook, row.ClientId), row.Webhook.Version)
            : null;

    public async Task<IntegrationsResult<Versioned<CreatedWebhookDto>>> CreateAsync(CreateWebhookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!AllowListRules.TryNormalizeClientId(request.ClientId, out var clientId, out var clientError))
        {
            return IntegrationsError.Invalid("clientId", clientError);
        }

        if (SelfChangeError(clientId) is { } selfError)
        {
            return selfError;
        }

        if (Validate(request.Name, request.Url, request.EventTypes, request.Condition, out var details) is { } invalid)
        {
            return invalid;
        }

        if (await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId, cancellationToken) is not { } client)
        {
            return IntegrationsError.Invalid("clientId", $"Integration client '{clientId}' is not registered.");
        }

        if (await db.Webhooks.CountAsync(w => w.IntegrationClientId == client.Id, cancellationToken) >= MaxWebhooksPerClient)
        {
            return IntegrationsError.Invalid("clientId", $"A client can have at most {MaxWebhooksPerClient} webhooks.");
        }

        if (MissingKeyError() is { } missingKey)
        {
            return missingKey;
        }

        var now = timeProvider.GetUtcNow();
        var id = OrderedIds.Next(now);
        var secret = WebhookSignatures.NewSecret();
        var webhook = new WebhookSubscription(id, client.Id, details.Name, details.Url, protector.Protect(id, secret), now);
        webhook.Update(details.Name, details.Url, details.EventTypes, details.Condition, isEnabled: true, now);
        db.Webhooks.Add(webhook);
        await db.SaveChangesAsync(cancellationToken);

        Log.WebhookChanged(logger, webhook.Id, client.ClientId, "created");
        if (!client.IsEnabled || !client.Permissions.Contains(CorePermissions.EventsRead))
        {
            Log.WebhookNotEntitled(logger, webhook.Id, client.ClientId);
        }

        return new Versioned<CreatedWebhookDto>(new CreatedWebhookDto(ToDto(webhook, client.ClientId), secret), webhook.Version);
    }

    public async Task<IntegrationsResult<Versioned<WebhookDto>>> UpdateAsync(Guid id, UpdateWebhookRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (found, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found is not var (webhook, clientId))
        {
            return error ?? NotFound(id);
        }

        if (Validate(request.Name, request.Url, request.EventTypes, request.Condition, out var details) is { } invalid)
        {
            return invalid;
        }

        webhook.Update(details.Name, details.Url, details.EventTypes, details.Condition, request.IsEnabled, timeProvider.GetUtcNow());
        if (await SaveAsync(id, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        Log.WebhookChanged(logger, id, clientId, request.IsEnabled ? "updated" : "updated (disabled)");
        return new Versioned<WebhookDto>(ToDto(webhook, clientId), webhook.Version);
    }

    public async Task<IntegrationsResult<bool>> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (found, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found is not var (webhook, clientId))
        {
            return error ?? NotFound(id);
        }

        db.Webhooks.Remove(webhook);
        if (await SaveAsync(id, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        Log.WebhookChanged(logger, id, clientId, "deleted");
        return true;
    }

    /// <summary>Replaces the signing secret. The old one stops working at once, so update the receiver straight after.</summary>
    public async Task<IntegrationsResult<Versioned<WebhookSecretDto>>> RotateSecretAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (found, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found is not var (webhook, clientId))
        {
            return error ?? NotFound(id);
        }

        if (MissingKeyError() is { } missingKey)
        {
            return missingKey;
        }

        var secret = WebhookSignatures.NewSecret();
        webhook.RotateSecret(protector.Protect(id, secret), timeProvider.GetUtcNow());
        if (await SaveAsync(id, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        Log.WebhookChanged(logger, id, clientId, "secret rotated");
        return new Versioned<WebhookSecretDto>(new WebhookSecretDto(secret), webhook.Version);
    }

    /// <summary>A new secret is never stored unencrypted, so without a key there can't be one.</summary>
    private IntegrationsError? MissingKeyError()
    {
        if (protector.HasKey)
        {
            return null;
        }

        Log.WebhookSecretKeyMissing(logger);
        return IntegrationsError.Conflict("Webhook secrets can't be encrypted yet. Ask an operator to set Integrations:Webhooks:SecretKey on the server.");
    }

    public async Task<IntegrationsResult<IReadOnlyList<WebhookDeliveryDto>>> ListDeliveriesAsync(
        Guid id, WebhookDeliveryState? status, int? limit, CancellationToken cancellationToken)
    {
        if (!await db.Webhooks.AnyAsync(w => w.Id == id, cancellationToken))
        {
            return NotFound(id);
        }

        if (limit is < 1 or > MaxDeliveriesPage)
        {
            return IntegrationsError.Invalid("limit", $"Limit must be 1-{MaxDeliveriesPage}.");
        }

        var query = db.WebhookDeliveries.AsNoTracking().Where(d => d.SubscriptionId == id);
        if (status is { } state)
        {
            var domainStatus = ToDomain(state);
            query = query.Where(d => d.Status == domainStatus);
        }

        var deliveries = await query.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(limit ?? 50).ToListAsync(cancellationToken);
        return deliveries.Select(ToDto).ToList();
    }

    /// <summary>Queues a delivery to be sent again from scratch, e.g. after a dead-lettered receiver was fixed.</summary>
    public async Task<IntegrationsResult<WebhookDeliveryDto>> RedeliverAsync(Guid id, Guid deliveryId, CancellationToken cancellationToken)
    {
        if (await Query().SingleOrDefaultAsync(x => x.Webhook.Id == id, cancellationToken) is not { } row)
        {
            return NotFound(id);
        }

        if (SelfChangeError(row.ClientId) is { } selfError)
        {
            return selfError;
        }

        if (!row.Webhook.IsEnabled)
        {
            return IntegrationsError.Conflict("The webhook is disabled. Enable it before redelivering.");
        }

        if (await db.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId && d.SubscriptionId == id, cancellationToken) is not { } delivery)
        {
            return IntegrationsError.NotFound($"Delivery {deliveryId} not found for webhook {id}.");
        }

        var now = timeProvider.GetUtcNow();
        if (delivery.LeasedUntil > now)
        {
            return IntegrationsError.Conflict("The delivery is being sent right now. Check its status shortly.");
        }

        delivery.Redeliver(now);
        await db.SaveChangesAsync(cancellationToken);
        Log.WebhookRedelivered(logger, deliveryId, id);
        return ToDto(delivery);
    }

    private IQueryable<WebhookRow> Query() =>
        db.Webhooks.AsNoTracking().Join(db.Clients, w => w.IntegrationClientId, c => c.Id, (w, c) => new WebhookRow { Webhook = w, ClientId = c.ClientId });

    private async Task<((WebhookSubscription Webhook, string ClientId)? Found, IntegrationsError? Error)> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await db.Webhooks
            .Where(w => w.Id == id)
            .Join(db.Clients, w => w.IntegrationClientId, c => c.Id, (w, c) => new { Webhook = w, c.ClientId })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return (null, NotFound(id));
        }

        if (SelfChangeError(found.ClientId) is { } selfError)
        {
            return (null, selfError);
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, IntegrationsError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != found.Webhook.Version)
        {
            Log.WebhookConflict(logger, id);
            return (null, IntegrationsError.PreconditionFailed);
        }

        return ((found.Webhook, found.ClientId), null);
    }

    private async Task<IntegrationsError?> SaveAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            Log.WebhookConflict(logger, id);
            return IntegrationsError.PreconditionFailed;
        }
    }

    private IntegrationsError? Validate(string? name, string? url, IReadOnlyList<string>? eventTypes, JsonObject? condition, out WebhookDetails details)
    {
        details = default;
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length is 0 or > WebhookSubscription.NameMaxLength)
        {
            return IntegrationsError.Invalid("name", $"Name is required: at most {WebhookSubscription.NameMaxLength} characters.");
        }

        var settings = options.CurrentValue.Webhooks;
        if (!WebhookTargets.TryValidateUrl(url, settings.AllowInsecureUrls, WebhookTargets.ParseNetworks(settings.AllowedPrivateNetworks), out var normalizedUrl, out var urlError))
        {
            return IntegrationsError.Invalid("url", urlError);
        }

        var types = (eventTypes ?? []).Select(t => t?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (types.Count == 0 || types.Any(t => !PublicEvents.IsPublic(t)))
        {
            return IntegrationsError.Invalid("eventTypes", $"Choose one or more event types: {string.Join(", ", PublicEvents.Types.Order(StringComparer.Ordinal))}.");
        }

        if (condition is not null)
        {
            if (condition.ToJsonString().Length > MaxConditionLength)
            {
                return IntegrationsError.Invalid("condition", $"The condition must be at most {MaxConditionLength} characters of JSON.");
            }

            if (evaluator.FindUnknownOperators(condition) is { Count: > 0 } unknownOperators)
            {
                return IntegrationsError.Invalid("condition", $"Unknown JSON Logic operators: {string.Join(", ", unknownOperators)}.");
            }
        }

        details = new WebhookDetails(trimmedName, normalizedUrl, types, condition?.DeepClone().AsObject());
        return null;
    }

    private IntegrationsError? SelfChangeError(string clientId) =>
        IntegrationCallers.IsSelfOrUnidentified(httpContextAccessor.HttpContext?.User, securityOptions.CurrentValue, clientId)
            ? IntegrationsError.Forbidden("An integration can't manage its own webhooks.")
            : null;

    private static IntegrationsError NotFound(Guid id) => IntegrationsError.NotFound($"Webhook {id} not found.");

    private static WebhookDto ToDto(WebhookSubscription w, string clientId) =>
        new(w.Id, clientId, w.Name, w.Url, w.EventTypes, w.Condition, w.IsEnabled, w.CreatedAt, w.UpdatedAt);

    private static WebhookDeliveryDto ToDto(WebhookDelivery d) => new(
        d.Id,
        d.EventId,
        d.EventType,
        d.Status switch
        {
            WebhookDeliveryStatus.Succeeded => WebhookDeliveryState.Succeeded,
            WebhookDeliveryStatus.DeadLettered => WebhookDeliveryState.DeadLettered,
            _ => WebhookDeliveryState.Pending,
        },
        d.Attempts,
        d.Status == WebhookDeliveryStatus.Pending ? d.NextAttemptAt : null,
        d.LastStatusCode,
        d.LastError,
        d.CreatedAt,
        d.LastAttemptAt,
        d.DeliveredAt);

    private static WebhookDeliveryStatus ToDomain(WebhookDeliveryState state) => state switch
    {
        WebhookDeliveryState.Succeeded => WebhookDeliveryStatus.Succeeded,
        WebhookDeliveryState.DeadLettered => WebhookDeliveryStatus.DeadLettered,
        _ => WebhookDeliveryStatus.Pending,
    };

    // An object initializer (not a constructor) so EF can translate filters on it.
    private sealed class WebhookRow
    {
        public required WebhookSubscription Webhook { get; init; }

        public required string ClientId { get; init; }
    }

    private readonly record struct WebhookDetails(string Name, string Url, List<string> EventTypes, JsonObject? Condition);
}
