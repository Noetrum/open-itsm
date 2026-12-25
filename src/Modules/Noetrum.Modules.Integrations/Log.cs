using System.Net;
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
}
