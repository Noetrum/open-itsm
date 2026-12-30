using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Noetrum.Modules.Integrations;

internal static partial class Log
{
    [LoggerMessage(EventId = 7001, Level = LogLevel.Debug, Message = "Loaded allow lists: {OriginCount} browser origins, {NetworkCount} client networks")]
    public static partial void AllowListsLoaded(ILogger logger, int originCount, int networkCount);

    [LoggerMessage(EventId = 7002, Level = LogLevel.Error, Message = "Ignoring unparseable stored network {Network} for client {ClientId}")]
    public static partial void InvalidStoredNetwork(ILogger logger, string clientId, string network);

    [LoggerMessage(EventId = 7003, Level = LogLevel.Warning, Message = "Rejected service principal {ClientId} calling from {RemoteAddress}: {Reason}")]
    public static partial void ClientNetworkDenied(ILogger logger, string? clientId, IPAddress? remoteAddress, string reason);

    [LoggerMessage(EventId = 7004, Level = LogLevel.Information, Message = "Browser origin {Origin} {Change}")]
    public static partial void OriginChanged(ILogger logger, string origin, string change);

    [LoggerMessage(EventId = 7005, Level = LogLevel.Information, Message = "Network {Network} for client {ClientId} {Change}")]
    public static partial void NetworkChanged(ILogger logger, string clientId, string network, string change);

    [LoggerMessage(EventId = 7006, Level = LogLevel.Warning, Message = "Client {ClientId} may now call the API from any address ({Network})")]
    public static partial void NetworkAllowsAnyAddress(ILogger logger, string clientId, string network);

    [LoggerMessage(EventId = 7007, Level = LogLevel.Debug, Message = "Cross-origin request from {Origin} isn't in the allow list; no CORS headers sent")]
    public static partial void OriginNotAllowed(ILogger logger, string origin);

    [LoggerMessage(EventId = 7008, Level = LogLevel.Warning, Message = "Rejected service principal {ClientId}: the integration client isn't registered or is disabled")]
    public static partial void ClientNotRegistered(ILogger logger, string clientId);

    [LoggerMessage(EventId = 7009, Level = LogLevel.Warning, Message = "Rejected API key {KeyPrefix}: {Reason}")]
    public static partial void ApiKeyRejected(ILogger logger, string keyPrefix, string reason);

    [LoggerMessage(EventId = 7010, Level = LogLevel.Debug, Message = "Authenticated integration client {ClientId} with API key {KeyPrefix}")]
    public static partial void ApiKeyAccepted(ILogger logger, string clientId, string keyPrefix);

    [LoggerMessage(EventId = 7011, Level = LogLevel.Warning, Message = "Rate limit reached for {Caller} on {Path}; retry after {RetryAfterSeconds}s")]
    public static partial void RateLimited(ILogger logger, string caller, PathString path, int retryAfterSeconds);

    [LoggerMessage(EventId = 7020, Level = LogLevel.Information, Message = "Integration client {ClientId} {Change}")]
    public static partial void ClientChanged(ILogger logger, string clientId, string change);

    [LoggerMessage(EventId = 7021, Level = LogLevel.Warning, Message = "Integration client {ClientId} now holds {Count} permissions (privileged change: {Privileged})")]
    public static partial void ClientPermissionsChanged(ILogger logger, string clientId, int count, bool privileged);

    [LoggerMessage(EventId = 7022, Level = LogLevel.Warning, Message = "Denied changing privileged permissions {Permissions} of integration client {ClientId}")]
    public static partial void ClientPermissionsDenied(ILogger logger, string clientId, string permissions);

    [LoggerMessage(EventId = 7023, Level = LogLevel.Information, Message = "Integration client {ClientId} changed concurrently; rejected a stale write")]
    public static partial void ClientConflict(ILogger logger, string clientId);

    [LoggerMessage(EventId = 7024, Level = LogLevel.Warning, Message = "Issued API key {KeyPrefix} for integration client {ClientId}, expiring {ExpiresAt}")]
    public static partial void ApiKeyIssued(ILogger logger, string clientId, string keyPrefix, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 7025, Level = LogLevel.Warning, Message = "Revoked API key {KeyPrefix} of integration client {ClientId}")]
    public static partial void ApiKeyRevoked(ILogger logger, string clientId, string keyPrefix);

    [LoggerMessage(EventId = 7026, Level = LogLevel.Warning, Message = "Denied issuing a privileged API key for integration client {ClientId}")]
    public static partial void ApiKeyDenied(ILogger logger, string clientId);

    [LoggerMessage(EventId = 7040, Level = LogLevel.Information, Message = "Device {ExternalId} enrolled with integration client {ClientId}; its key {KeyPrefix} expires {ExpiresAt}")]
    public static partial void AgentEnrolled(ILogger logger, string externalId, string clientId, string keyPrefix, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 7041, Level = LogLevel.Warning, Message = "Refused to enrol device {ExternalId} with integration client {ClientId}: {Reason}")]
    public static partial void EnrolmentRefused(ILogger logger, string externalId, string clientId, string reason);

    [LoggerMessage(EventId = 7042, Level = LogLevel.Warning, Message = "Refused an enrolment with integration client {ClientId}: its credential holds more than the enrolment permission")]
    public static partial void EnrolmentKeyTooBroad(ILogger logger, string clientId);

    [LoggerMessage(EventId = 7043, Level = LogLevel.Warning, Message = "Refused an enrolment with integration client {ClientId}: it has {Limit} devices already")]
    public static partial void TooManyAgents(ILogger logger, string clientId, int limit);

    [LoggerMessage(EventId = 7044, Level = LogLevel.Information, Message = "Device {ExternalId} of integration client {ClientId} renewed its key: {KeyPrefix} expires {ExpiresAt}")]
    public static partial void AgentKeyRenewed(ILogger logger, string externalId, string clientId, string keyPrefix, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 7045, Level = LogLevel.Warning, Message = "Device {ExternalId} of integration client {ClientId} was {Change}")]
    public static partial void AgentChanged(ILogger logger, string externalId, string clientId, string change);

    [LoggerMessage(EventId = 7046, Level = LogLevel.Information, Message = "A device of integration client {ClientId} changed concurrently; rejected a stale write")]
    public static partial void AgentConflict(ILogger logger, string clientId);

    [LoggerMessage(EventId = 7047, Level = LogLevel.Debug, Message = "Authenticated device {ExternalId} of integration client {ClientId} with key {KeyPrefix}")]
    public static partial void AgentAccepted(ILogger logger, string externalId, string clientId, string keyPrefix);

    [LoggerMessage(EventId = 7048, Level = LogLevel.Warning, Message = "Rejected device {ExternalId} of integration client {ClientId} on {Path}: agents may not call it")]
    public static partial void AgentEndpointDenied(ILogger logger, string externalId, string? clientId, PathString path);

    [LoggerMessage(EventId = 7030, Level = LogLevel.Information, Message = "Webhook {WebhookId} of integration client {ClientId} {Change}")]
    public static partial void WebhookChanged(ILogger logger, Guid webhookId, string clientId, string change);

    [LoggerMessage(EventId = 7031, Level = LogLevel.Warning, Message = "Webhook {WebhookId} won't receive events until integration client {ClientId} is enabled and holds events.read")]
    public static partial void WebhookNotEntitled(ILogger logger, Guid webhookId, string clientId);

    [LoggerMessage(EventId = 7032, Level = LogLevel.Information, Message = "Webhook {WebhookId} changed concurrently; rejected a stale write")]
    public static partial void WebhookConflict(ILogger logger, Guid webhookId);

    [LoggerMessage(EventId = 7033, Level = LogLevel.Information, Message = "Queued delivery {DeliveryId} of webhook {WebhookId} for redelivery")]
    public static partial void WebhookRedelivered(ILogger logger, Guid deliveryId, Guid webhookId);

    [LoggerMessage(EventId = 7034, Level = LogLevel.Debug, Message = "Event feed read after {After}: {Count} events")]
    public static partial void EventFeedRead(ILogger logger, long after, int count);
}
