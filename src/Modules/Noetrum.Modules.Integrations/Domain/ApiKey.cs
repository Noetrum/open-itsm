using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// An API key for an integration client. Only a SHA-256 hash of the secret is stored; the full key is shown
/// once, when it's created. Keys always expire and can be revoked; revoked keys are kept for the audit trail.
/// </summary>
[Audited("integrations.api_key")]
public sealed class ApiKey(Guid id, Guid integrationClientId, string name, string prefix, byte[] secretHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
{
    public const int NameMaxLength = 100;

    public Guid Id { get; private init; } = id;

    public Guid IntegrationClientId { get; private init; } = integrationClientId;

    public string Name { get; private init; } = name;

    /// <summary>The public part of the key, used to find it. Safe to log and show.</summary>
    public string Prefix { get; private init; } = prefix;

    [AuditIgnore]
    public byte[] SecretHash { get; private init; } = secretHash;

    /// <summary>Narrows the client's permissions for this key; empty means all of the client's permissions.</summary>
    public List<string> Permissions { get; init; } = [];

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public DateTimeOffset ExpiresAt { get; private init; } = expiresAt;

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
