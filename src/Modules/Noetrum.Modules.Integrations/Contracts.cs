namespace Noetrum.Modules.Integrations;

/// <param name="Origin">Scheme, host and optional port, e.g. <c>https://portal.example.com</c>. HTTPS only; no wildcards.</param>
public sealed record AddAllowedOriginRequest(string? Origin, string? Description);

public sealed record AllowedOriginDto(Guid Id, string Origin, string Description, DateTimeOffset CreatedAt);

/// <param name="ClientId">The integration's OAuth client (application) id, as in its tokens' <c>azp</c>/<c>appid</c>/<c>client_id</c> claim.</param>
/// <param name="Network">An IP address or CIDR range, e.g. <c>203.0.113.0/24</c>. Use <c>0.0.0.0/0</c> and <c>::/0</c> to allow any address.</param>
public sealed record AddAllowedNetworkRequest(string? ClientId, string? Network, string? Description);

public sealed record AllowedNetworkDto(Guid Id, string ClientId, string Network, string Description, DateTimeOffset CreatedAt);

public enum IntegrationsErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
}

public sealed record IntegrationsError(IntegrationsErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static IntegrationsError Invalid(string field, string message) => new(IntegrationsErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static IntegrationsError NotFound(string message) => Single(IntegrationsErrorKind.NotFound, message);

    public static IntegrationsError Forbidden(string message) => Single(IntegrationsErrorKind.Forbidden, message);

    public static IntegrationsError Conflict(string message) => Single(IntegrationsErrorKind.Conflict, message);

    private static IntegrationsError Single(IntegrationsErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record IntegrationsResult<T>(T? Value, IntegrationsError? Error)
{
    public static implicit operator IntegrationsResult<T>(IntegrationsError error) => new(default, error);

    public static implicit operator IntegrationsResult<T>(T value) => new(value, null);
}
