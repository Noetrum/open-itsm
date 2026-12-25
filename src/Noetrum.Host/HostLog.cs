namespace Noetrum.Host;

internal static partial class HostLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Noetrum starting in {Environment}; accepting tokens from {Authority} for audience {Audience}")]
    public static partial void Starting(ILogger logger, string environment, Uri? authority, string audience);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "API documentation is exposed anonymously at /openapi and /scalar")]
    public static partial void DocsExposed(ILogger logger);
}
