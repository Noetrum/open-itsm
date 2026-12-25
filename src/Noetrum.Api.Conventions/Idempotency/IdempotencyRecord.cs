namespace Noetrum.Api.Conventions.Idempotency;

/// <summary>A POST seen with an <c>Idempotency-Key</c>: the request fingerprint and, once finished, the response to replay.</summary>
public sealed class IdempotencyRecord
{
    public const int KeyMaxLength = 255;
    public const int ScopeMaxLength = 255;

    public IdempotencyRecord(Guid id, string scope, string key, string requestHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Id = id;
        Scope = scope;
        Key = key;
        RequestHash = requestHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; private init; }

    /// <summary>The caller's subject: keys from different callers never collide or replay to each other.</summary>
    public string Scope { get; private init; }

    public string Key { get; private init; }

    /// <summary>SHA-256 of method, path, query and body; reusing a key for a different request is rejected.</summary>
    public string RequestHash { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset ExpiresAt { get; private init; }

    /// <summary><c>null</c> while the original request is still running.</summary>
    public int? StatusCode { get; private set; }

    public string? ContentType { get; private set; }

    public string? Location { get; private set; }

    public string? ETag { get; private set; }

    public byte[]? Body { get; private set; }

    public void Complete(int statusCode, string? contentType, string? location, string? etag, byte[] body)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        Location = location;
        ETag = etag;
        Body = body;
    }
}
