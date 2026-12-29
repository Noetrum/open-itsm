using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Api.Conventions.Idempotency;

/// <summary>
/// Makes <c>POST /api/...</c> safe to retry: the first request with an <c>Idempotency-Key</c> runs and
/// its response is stored; repeats with the same key and request get the stored response back
/// (marked <c>Idempotent-Replayed: true</c>). Keys are scoped to the caller. Reusing a key for a
/// different request returns 422, and a repeat while the first is still running returns 409.
/// Responses of endpoints marked <see cref="ReturnsSecretMetadata"/> are never stored: the key is remembered
/// so the request can't run twice, and a repeat returns 409.
/// Runs after authorization, so rejected requests never reserve a key.
/// </summary>
internal sealed partial class IdempotencyMiddleware(
    RequestDelegate next,
    IOptionsMonitor<IdempotencyOptions> options,
    IOptionsMonitor<SecurityOptions> security,
    TimeProvider timeProvider,
    ILogger<IdempotencyMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IdempotencyDbContext db)
    {
        var request = context.Request;
        if (!HttpMethods.IsPost(request.Method) || !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
            !request.Headers.TryGetValue(IdempotencyHeaders.Key, out var values))
        {
            await next(context);
            return;
        }

        var key = values.ToString();
        if (values.Count != 1 || !IsValidKey(key))
        {
            await Problem(context, StatusCodes.Status400BadRequest, $"{IdempotencyHeaders.Key} must be 1-{IdempotencyRecord.KeyMaxLength} visible ASCII characters.");
            return;
        }

        var scope = context.User.FindFirst(security.CurrentValue.SubjectClaimType)?.Value;
        if (string.IsNullOrEmpty(scope) || scope.Length > IdempotencyRecord.ScopeMaxLength)
        {
            await next(context);
            return;
        }

        var settings = options.CurrentValue;
        if (await HashRequestAsync(request, settings.MaxRequestBytes, context.RequestAborted) is not { } hash)
        {
            await Problem(context, StatusCodes.Status413PayloadTooLarge, $"Requests with {IdempotencyHeaders.Key} are limited to {settings.MaxRequestBytes} bytes.");
            return;
        }

        var now = timeProvider.GetUtcNow();
        var existing = await db.Records.SingleOrDefaultAsync(r => r.Scope == scope && r.Key == key, context.RequestAborted);
        if (existing is not null && !IsReplaceable(existing, settings, now))
        {
            await RespondToRepeatAsync(context, existing, hash);
            return;
        }

        if (existing is not null)
        {
            // Expired, or reserved by a request that never finished (e.g. the process stopped).
            // Set-based so a concurrent cleanup that already deleted it doesn't fail this request.
            LogReplacing(logger, context.Request.Path, existing.StatusCode is null);
            await db.Records.Where(r => r.Id == existing.Id).ExecuteDeleteAsync(context.RequestAborted);
            db.Entry(existing).State = EntityState.Detached;
        }

        var record = new IdempotencyRecord(OrderedIds.Next(now), scope, key, hash, now, now + settings.Retention);
        db.Records.Add(record);
        try
        {
            await db.SaveChangesAsync(context.RequestAborted);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request with the same key reserved it first.
            await Problem(context, StatusCodes.Status409Conflict, "A request with this Idempotency-Key is still in progress.");
            return;
        }

        await RunAndStoreAsync(context, db, record, settings);
    }

    private async Task RunAndStoreAsync(HttpContext context, IdempotencyDbContext db, IdempotencyRecord record, IdempotencyOptions settings)
    {
        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        catch
        {
            // Release the key so the client can retry, then let the original error propagate unchanged.
            context.Response.Body = originalBody;
            await ReleaseAsync(db, record);
            throw;
        }

        context.Response.Body = originalBody;
        var response = context.Response;
        if (!IsStorable(response.StatusCode) || buffer.Length > settings.MaxResponseBytes)
        {
            db.Records.Remove(record);
        }
        else
        {
            // The database and its backups must never hold a secret that is shown once.
            var withheld = HoldsSecret(context, response.StatusCode);
            record.Complete(response.StatusCode, response.ContentType, response.Headers.Location.ToString() is { Length: > 0 } location ? location : null,
                response.Headers.ETag.ToString() is { Length: > 0 } etag ? etag : null, withheld ? [] : buffer.ToArray());
            if (withheld)
            {
                LogBodyWithheld(logger, context.Request.Path);
            }
        }

        // Stored even if the client disconnected: the work is done and a retry should replay it.
        await db.SaveChangesAsync(CancellationToken.None);

        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody, context.RequestAborted);
    }

    private async Task ReleaseAsync(IdempotencyDbContext db, IdempotencyRecord record)
    {
        try
        {
            db.Records.Remove(record);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException ex)
        {
            // Don't hide the request's own exception; the reservation lapses after InProgressTimeout.
            LogReleaseFailed(logger, ex);
        }
    }

    /// <summary>Server errors and transient refusals aren't remembered, so a retry runs the request again.</summary>
    internal static bool IsStorable(int statusCode) =>
        statusCode < 500 && statusCode is not (StatusCodes.Status408RequestTimeout or StatusCodes.Status409Conflict
            or 425 /* Too Early */ or StatusCodes.Status429TooManyRequests);

    /// <summary>Errors from these endpoints hold no secret, so they're stored and replayed as usual.</summary>
    private static bool HoldsSecret(HttpContext context, int statusCode) =>
        statusCode is >= 200 and < 300 && context.GetEndpoint()?.Metadata.GetMetadata<ReturnsSecretMetadata>() is not null;

    private static bool IsReplaceable(IdempotencyRecord record, IdempotencyOptions settings, DateTimeOffset now) =>
        record.ExpiresAt <= now || (record.StatusCode is null && record.CreatedAt + settings.InProgressTimeout <= now);

    private async Task RespondToRepeatAsync(HttpContext context, IdempotencyRecord existing, string hash)
    {
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(existing.RequestHash), Encoding.ASCII.GetBytes(hash)))
        {
            LogMismatch(logger, context.Request.Path);
            await Problem(context, StatusCodes.Status422UnprocessableEntity, "This Idempotency-Key was already used for a different request.");
            return;
        }

        if (existing.StatusCode is not { } status)
        {
            await Problem(context, StatusCodes.Status409Conflict, "A request with this Idempotency-Key is still in progress.");
            return;
        }

        if (HoldsSecret(context, status))
        {
            LogSecretRepeatRefused(logger, context.Request.Path);
            await Problem(context, StatusCodes.Status409Conflict,
                "This request already succeeded. Its response held a secret, which is shown only once and isn't stored. If you didn't receive it, revoke or rotate it and use a new Idempotency-Key.");
            return;
        }

        LogReplayed(logger, context.Request.Path, status);
        var response = context.Response;
        response.StatusCode = status;
        response.Headers[IdempotencyHeaders.Replayed] = "true";
        if (existing.ContentType is not null)
        {
            response.ContentType = existing.ContentType;
        }

        if (existing.Location is not null)
        {
            response.Headers.Location = existing.Location;
        }

        if (existing.ETag is not null)
        {
            response.Headers.ETag = existing.ETag;
        }

        if (existing.Body is { Length: > 0 } body)
        {
            await response.Body.WriteAsync(body, context.RequestAborted);
        }
    }

    private static async Task<string?> HashRequestAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        using var body = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (body.Length + read > maxBytes)
            {
                return null;
            }

            body.Write(chunk, 0, read);
        }

        request.Body.Position = 0;
        return ComputeHash(request.Method, $"{request.Path}{request.QueryString}", body.GetBuffer().AsSpan(0, (int)body.Length));
    }

    /// <summary>Fingerprint of a request: SHA-256 over method, path with query, and body, as lowercase hex.</summary>
    internal static string ComputeHash(string method, string pathAndQuery, ReadOnlySpan<byte> body)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes($"{method.ToUpperInvariant()}\n{pathAndQuery}\n"));
        sha.AppendData(body);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static bool IsValidKey(string key) =>
        key.Length is > 0 and <= IdempotencyRecord.KeyMaxLength && key.All(c => c is >= '!' and <= '~');

    private static Task Problem(HttpContext context, int status, string detail) =>
        Results.Problem(statusCode: status, detail: detail).ExecuteAsync(context);

    [LoggerMessage(EventId = 7000, Level = LogLevel.Information, Message = "Replayed stored response {StatusCode} for {Path}")]
    private static partial void LogReplayed(ILogger logger, PathString path, int statusCode);

    [LoggerMessage(EventId = 7002, Level = LogLevel.Information, Message = "Replacing idempotency key on {Path}; abandoned in progress: {Abandoned}")]
    private static partial void LogReplacing(ILogger logger, PathString path, bool abandoned);

    [LoggerMessage(EventId = 7003, Level = LogLevel.Error, Message = "Could not release idempotency key after a failed request")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 7004, Level = LogLevel.Debug, Message = "Remembered the idempotency key on {Path} without the response body, which holds a secret")]
    private static partial void LogBodyWithheld(ILogger logger, PathString path);

    [LoggerMessage(EventId = 7005, Level = LogLevel.Information, Message = "Refused to repeat a finished request on {Path}: its response held a secret that isn't stored")]
    private static partial void LogSecretRepeatRefused(ILogger logger, PathString path);

    [LoggerMessage(EventId = 7001, Level = LogLevel.Warning, Message = "Idempotency-Key reused with a different request on {Path}")]
    private static partial void LogMismatch(ILogger logger, PathString path);
}
