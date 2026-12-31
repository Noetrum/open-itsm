using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Diagnostics;

namespace Noetrum.Host;

/// <summary>
/// A body that names a property twice is refused as it's read. For most types that's a <see cref="JsonException"/>, which is a bad
/// request already, but a <see cref="JsonObject"/> (a merge patch, extension fields) throws an <see cref="ArgumentException"/>,
/// which would be a server failure. A converter of our own could change that, but hides the type from the OpenAPI document.
/// </summary>
internal sealed partial class DuplicatePropertyExceptionHandler(IProblemDetailsService problems, ILogger<DuplicatePropertyExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>What reads a <see cref="JsonObject"/>. Any other duplicate key is a mistake of ours, and stays a server failure.</summary>
    private const string Reader = "System.Text.Json.Serialization.Converters.JsonObjectConverter";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not ArgumentException || !new StackTrace(exception).GetFrames().Any(f => f.GetMethod()?.DeclaringType?.FullName == Reader))
        {
            return false;
        }

        LogRefused(logger, httpContext.Request.Method, httpContext.GetEndpoint()?.DisplayName);
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status400BadRequest, Detail = "An object in the request has the same property more than once." },
        });
    }

    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "Refused {Method} {Endpoint}: an object in the body has the same property more than once")]
    private static partial void LogRefused(ILogger logger, string method, string? endpoint);
}
