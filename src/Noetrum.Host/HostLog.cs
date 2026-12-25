namespace Noetrum.Host;

internal static partial class HostLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Noetrum starting in {Environment}; accepting tokens from {Authority} for audience {Audience}")]
    public static partial void Starting(ILogger logger, string environment, Uri? authority, string audience);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "API documentation is exposed anonymously at /openapi and /scalar")]
    public static partial void DocsExposed(ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Serving the web app from {RootPath}")]
    public static partial void WebAppServed(ILogger logger, string rootPath);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "No web app build found at {RootPath}; serving the API and /app-config.json only")]
    public static partial void WebAppNotFound(ILogger logger, string rootPath);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Web app hosting is disabled (WebApp:Enabled=false)")]
    public static partial void WebAppDisabled(ILogger logger);

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Trusting X-Forwarded-For/Proto from proxies {TrustedProxies}")]
    public static partial void TrustingProxies(ILogger logger, string[] trustedProxies);
}
