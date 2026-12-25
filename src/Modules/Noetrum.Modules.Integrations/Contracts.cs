namespace Noetrum.Modules.Integrations;

/// <param name="Origin">Scheme, host and optional port, e.g. <c>https://portal.example.com</c>. HTTPS only; no wildcards.</param>
public sealed record AddAllowedOriginRequest(string? Origin, string? Description);

public sealed record AllowedOriginDto(Guid Id, string Origin, string Description, DateTimeOffset CreatedAt);

/// <param name="ClientId">The integration's OAuth client (application) id, as in its tokens' <c>azp</c>/<c>appid</c>/<c>client_id</c> claim.</param>
/// <param name="Network">An IP address or CIDR range, e.g. <c>203.0.113.0/24</c>. Use <c>0.0.0.0/0</c> and <c>::/0</c> to allow any address.</param>
public sealed record AddAllowedNetworkRequest(string? ClientId, string? Network, string? Description);

public sealed record AllowedNetworkDto(Guid Id, string ClientId, string Network, string Description, DateTimeOffset CreatedAt);

/// <param name="ClientId">The OAuth client (application) id the integration's tokens carry, or any unique name for a client that only uses API keys.</param>
/// <param name="RateLimitPerMinute">Requests per minute; omit for the configured default.</param>
public sealed record CreateIntegrationClientRequest(string? ClientId, string? Name, string? Description = null, int? RateLimitPerMinute = null);

public sealed record UpdateIntegrationClientRequest(string? Name, string? Description = null, bool IsEnabled = true, int? RateLimitPerMinute = null);

public sealed record IntegrationClientDto(
    string ClientId,
    string Name,
    string Description,
    bool IsEnabled,
    IReadOnlyList<string> Permissions,
    int? RateLimitPerMinute,
    int ActiveApiKeys,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <param name="Permissions">Permission names from <c>GET /api/v1/permissions</c>. The client holds them at scope All.</param>
public sealed record SetClientPermissionsRequest(IReadOnlyList<string>? Permissions);

public sealed record ClientPermissionsDto(string ClientId, string Name, bool IsEnabled, IReadOnlyList<string> Permissions);

/// <param name="ExpiresAt">Required; at most 365 days ahead.</param>
/// <param name="Permissions">Optional: limits this key to some of the client's permissions. Omit for all of them.</param>
public sealed record CreateApiKeyRequest(string? Name, DateTimeOffset? ExpiresAt, IReadOnlyList<string>? Permissions = null);

public enum ApiKeyStatus
{
    Active,
    Expired,
    Revoked,
}

public sealed record ApiKeyDto(
    Guid Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Permissions,
    ApiKeyStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);

/// <param name="Key">The full key. It is shown only in this response; store it in a secret manager.</param>
public sealed record CreatedApiKeyDto(ApiKeyDto ApiKey, string Key);

public sealed record Versioned<T>(T Value, uint Version);

public enum IntegrationsErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record IntegrationsError(IntegrationsErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static IntegrationsError Invalid(string field, string message) => new(IntegrationsErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static IntegrationsError NotFound(string message) => Single(IntegrationsErrorKind.NotFound, message);

    public static IntegrationsError Forbidden(string message) => Single(IntegrationsErrorKind.Forbidden, message);

    public static IntegrationsError Conflict(string message) => Single(IntegrationsErrorKind.Conflict, message);

    public static IntegrationsError PreconditionRequired { get; } = Single(IntegrationsErrorKind.PreconditionRequired, "Send the current ETag in If-Match.");

    public static IntegrationsError PreconditionFailed { get; } = Single(IntegrationsErrorKind.PreconditionFailed, "The integration client changed since you read it. Reload it and try again.");

    private static IntegrationsError Single(IntegrationsErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record IntegrationsResult<T>(T? Value, IntegrationsError? Error)
{
    public static implicit operator IntegrationsResult<T>(IntegrationsError error) => new(default, error);

    public static implicit operator IntegrationsResult<T>(T value) => new(value, null);
}
