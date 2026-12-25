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

    [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "Service principal {Subject} granted {Granted} permissions; ignored {Ignored} unknown claims")]
    public static partial void ServicePrincipalResolved(ILogger logger, string subject, int granted, int ignored);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Warning, Message = "Permission {Permission} denied for {Subject} on {Endpoint}")]
    public static partial void PermissionDenied(ILogger logger, string permission, string subject, string endpoint);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Error, Message = "Endpoint {Endpoint} requires unknown permission {Permission}; denying")]
    public static partial void UnknownPermission(ILogger logger, string endpoint, string permission);
}
