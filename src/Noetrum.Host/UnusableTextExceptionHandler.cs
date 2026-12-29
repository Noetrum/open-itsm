using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace Noetrum.Host;

/// <summary>
/// Any text a caller sends may hold characters that can't be used: PostgreSQL can't store or compare NUL, and half of
/// a surrogate pair (<c>"\ud800"</c>) isn't valid Unicode. This answers with a bad request wherever that comes to
/// light, instead of a server failure. Nothing was saved, because it's found before or by the statement that would.
/// </summary>
internal sealed partial class UnusableTextExceptionHandler(IProblemDetailsService problems, ILogger<UnusableTextExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>How System.Text.Json marks errors caused by the JSON itself, such as text that isn't valid Unicode.</summary>
    private const string InvalidJsonSource = "System.Text.Json.Rethrowable";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // EF Core wraps the database's error when saving, but not when querying.
        var sqlState = (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState;
        var unusable = sqlState is PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.UntranslatableCharacter
            || exception is InvalidOperationException { Source: InvalidJsonSource };
        if (!unusable)
        {
            return false;
        }

        LogRefused(logger, httpContext.Request.Method, httpContext.GetEndpoint()?.DisplayName, sqlState);
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status400BadRequest, Detail = "The request contains characters that can't be used, such as NUL." },
        });
    }

    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Refused {Method} {Endpoint}: it contains text that can't be used (database error: {SqlState})")]
    private static partial void LogRefused(ILogger logger, string method, string? endpoint, string? sqlState);
}
