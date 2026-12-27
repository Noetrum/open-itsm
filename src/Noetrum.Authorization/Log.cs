using Microsoft.Extensions.Logging;

namespace Noetrum.Authorization;

internal static partial class Log
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Warning, Message = "Authenticated principal has no '{ClaimType}' claim; granting no permissions")]
    public static partial void MissingSubject(ILogger logger, string claimType);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning, Message = "Bootstrap administrator {Subject} granted System Administrator from configuration; replace with a real role assignment")]
    public static partial void BootstrapAdminUsed(ILogger logger, string subject);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Debug, Message = "Resolved roles {Roles} for {Subject}")]
    public static partial void Resolved(ILogger logger, string subject, IReadOnlyList<string> roles);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "Integration client {ClientId} granted {Granted} of its {ClientGrants} permissions (narrowed by token: {Narrowed})")]
    public static partial void ServicePrincipalResolved(ILogger logger, string clientId, int granted, int clientGrants, bool narrowed);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning, Message = "Service principal token has no client id claim; granting no permissions")]
    public static partial void ServicePrincipalWithoutClientId(ILogger logger);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Warning, Message = "Integration client {ClientId} isn't registered or is disabled; granting no permissions")]
    public static partial void ServiceClientNotRegistered(ILogger logger, string clientId);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "{Subject} was deactivated; granting no permissions")]
    public static partial void PersonDeactivated(ILogger logger, string subject);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Warning, Message = "Permission {Permission} denied for {Subject} on {Endpoint}")]
    public static partial void PermissionDenied(ILogger logger, string permission, string subject, string endpoint);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Error, Message = "Endpoint {Endpoint} requires unknown permission {Permission}; denying")]
    public static partial void UnknownPermission(ILogger logger, string endpoint, string permission);
}
