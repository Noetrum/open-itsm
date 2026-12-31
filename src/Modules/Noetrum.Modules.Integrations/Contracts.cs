using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Noetrum.Modules.Integrations;

/// <param name="Origin">Scheme, host and optional port, e.g. <c>https://portal.example.com</c>. HTTPS only; no wildcards.</param>
public sealed record AddAllowedOriginRequest(string? Origin, string? Description);

public sealed record AllowedOriginDto(Guid Id, string Origin, string Description, DateTimeOffset CreatedAt);

/// <param name="ClientId">The integration's OAuth client (application) id, as in its tokens' <c>azp</c>/<c>appid</c>/<c>client_id</c> claim.</param>
/// <param name="Network">An IP address or CIDR range, e.g. <c>203.0.113.0/24</c>. Use <c>0.0.0.0/0</c> and <c>::/0</c> to allow any address.</param>
public sealed record AddAllowedNetworkRequest(string? ClientId, string? Network, string? Description);

public sealed record AllowedNetworkDto(Guid Id, string ClientId, string Network, string Description, DateTimeOffset CreatedAt);

/// <param name="ClientId">The OAuth client (application) id the integration's tokens carry, or any unique name for a client that only uses API keys.</param>
/// <param name="RateLimitPerMinute">Requests per minute; omit for the configured default.</param>
public sealed record CreateIntegrationClientRequest(string? ClientId, string? Name, string? Description = null, int? RateLimitPerMinute = null);

public sealed record UpdateIntegrationClientRequest(string? Name, string? Description = null, bool IsEnabled = true, int? RateLimitPerMinute = null);

public sealed record IntegrationClientDto(
    string ClientId,
    string Name,
    string Description,
    bool IsEnabled,
    IReadOnlyList<string> Permissions,
    int? RateLimitPerMinute,
    int ActiveApiKeys,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <param name="Permissions">Permission names from <c>GET /api/v1/permissions</c>. The client holds them at scope All.</param>
public sealed record SetClientPermissionsRequest(IReadOnlyList<string>? Permissions);

public sealed record ClientPermissionsDto(string ClientId, string Name, bool IsEnabled, IReadOnlyList<string> Permissions);

/// <param name="ExpiresAt">Required; at most 365 days ahead.</param>
/// <param name="Permissions">Optional: limits this key to some of the client's permissions. Omit for all of them.</param>
public sealed record CreateApiKeyRequest(string? Name, DateTimeOffset? ExpiresAt, IReadOnlyList<string>? Permissions = null);

public enum ApiKeyStatus
{
    Active,
    Expired,
    Revoked,
}

public sealed record ApiKeyDto(
    Guid Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Permissions,
    ApiKeyStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);

/// <param name="Key">The full key. It is shown only in this response; store it in a secret manager.</param>
public sealed record CreatedApiKeyDto(ApiKeyDto ApiKey, string Key);

/// <param name="ExternalId">The device's id in the fleet's reports. It must stay the same for as long as the device exists.</param>
/// <param name="Name">What people know the device by, such as its host name.</param>
public sealed record EnrolAgentRequest(string? ExternalId, string? Name);

/// <param name="ExternalId">The only device the key can report.</param>
/// <param name="Key">The full key. It is shown only in this response; store it where only the agent can read it.</param>
/// <param name="ExpiresAt">Renew the key before this time, or the device has to enrol again.</param>
public sealed record AgentKeyDto(string ExternalId, string Key, DateTimeOffset ExpiresAt);

public enum AgentStatus
{
    /// <summary>Enrolled, but its key hasn't been used yet.</summary>
    Pending,
    Active,

    /// <summary>Its key ran out before it was renewed. The device can enrol again.</summary>
    Expired,

    /// <summary>Its key was stopped, and it can't enrol again until it's released.</summary>
    Blocked,
}

public sealed record EnrolledAgentDto(Guid Id, string ExternalId, string Name, AgentStatus Status, DateTimeOffset EnrolledAt, DateTimeOffset? KeyExpiresAt);

/// <param name="Next">Pass as <c>after</c> for the next page; null on the last one.</param>
public sealed record EnrolledAgentPage(IReadOnlyList<EnrolledAgentDto> Items, Guid? Next);

public sealed record Versioned<T>(T Value, ulong Version);

/// <param name="ClientId">The integration client that owns the webhook. It must hold events.read for anything to be sent.</param>
/// <param name="EventTypes">Event types to send, e.g. workitem.created; an invalid list is answered with the valid types.</param>
/// <param name="Condition">Optional JSON Logic over the event (type, subject, data); only matching events are sent.</param>
public sealed record CreateWebhookRequest(string? ClientId, string? Name, string? Url, IReadOnlyList<string>? EventTypes, JsonObject? Condition = null);

public sealed record UpdateWebhookRequest(string? Name, string? Url, IReadOnlyList<string>? EventTypes, JsonObject? Condition = null, bool IsEnabled = true);

public sealed record WebhookDto(
    Guid Id,
    string ClientId,
    string Name,
    string Url,
    IReadOnlyList<string> EventTypes,
    JsonObject? Condition,
    bool IsEnabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <param name="Secret">The signing secret (whsec_...). It is shown only in this response.</param>
public sealed record CreatedWebhookDto(WebhookDto Webhook, string Secret);

/// <param name="Secret">The new signing secret, shown only in this response. The old one stops working at once.</param>
public sealed record WebhookSecretDto(string Secret);

/// <summary>Delivery state. Extensible: treat unknown values as "not finished".</summary>
public enum WebhookDeliveryState
{
    Pending,
    Succeeded,
    DeadLettered,
}

public sealed record WebhookDeliveryDto(
    Guid Id,
    Guid EventId,
    string EventType,
    WebhookDeliveryState Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? DeliveredAt);

/// <summary>A CloudEvents 1.0 event. Data holds ids, types, statuses and changed field names, never field values.</summary>
public sealed record CloudEventDto(
    [property: JsonPropertyName("specversion")] string SpecVersion,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("datacontenttype")] string DataContentType,
    [property: JsonPropertyName("data")] JsonObject Data);

/// <param name="Cursor">Pass as 'after' to get the next page. Events are in order; the same cursor always continues where this page ended.</param>
/// <param name="HasMore">True when another page is ready now.</param>
public sealed record EventPage(IReadOnlyList<CloudEventDto> Events, long Cursor, bool HasMore);

public enum IntegrationsErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record IntegrationsError(IntegrationsErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static IntegrationsError Invalid(string field, string message) => new(IntegrationsErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static IntegrationsError NotFound(string message) => Single(IntegrationsErrorKind.NotFound, message);

    public static IntegrationsError Forbidden(string message) => Single(IntegrationsErrorKind.Forbidden, message);

    public static IntegrationsError Conflict(string message) => Single(IntegrationsErrorKind.Conflict, message);

    public static IntegrationsError PreconditionRequired { get; } = Single(IntegrationsErrorKind.PreconditionRequired, "Send the current ETag in If-Match.");

    public static IntegrationsError PreconditionFailed { get; } = Single(IntegrationsErrorKind.PreconditionFailed, "It changed since you read it. Reload it and try again.");

    private static IntegrationsError Single(IntegrationsErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record IntegrationsResult<T>(T? Value, IntegrationsError? Error)
{
    public static implicit operator IntegrationsResult<T>(IntegrationsError error) => new(default, error);

    public static implicit operator IntegrationsResult<T>(T value) => new(value, null);
}
