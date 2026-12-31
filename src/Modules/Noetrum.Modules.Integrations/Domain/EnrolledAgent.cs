using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// A device whose agent has enrolled with a fleet's integration client, and the key it reports with. A new key, from enrolling or
/// renewing, waits until it's first used and only then replaces the current one. So an agent that never received the answer can ask
/// again, and once a copied key is renewed by whoever copied it, the real agent is locked out and the copy comes to light.
/// </summary>
[Audited("integrations.agent")]
public sealed class EnrolledAgent(Guid id, Guid integrationClientId, string externalId, string name, DateTimeOffset enrolledAt)
{
    public const int ExternalIdMaxLength = 200;
    public const int NameMaxLength = 200;

    public Guid Id { get; private init; } = id;

    public Guid IntegrationClientId { get; private init; } = integrationClientId;

    /// <summary>The device's id in the fleet's reports. The key works for no other.</summary>
    public string ExternalId { get; private init; } = externalId;

    /// <summary>What the device called itself when it enrolled, to recognise it by. Nothing relies on it.</summary>
    public string Name { get; private set; } = name;

    public DateTimeOffset EnrolledAt { get; private set; } = enrolledAt;

    public DateTimeOffset? BlockedAt { get; private set; }

    /// <summary>The public part of the current key; null until the first key is used.</summary>
    public string? KeyPrefix { get; private set; }

    [AuditIgnore]
    public byte[]? KeyHash { get; private set; }

    public DateTimeOffset? KeyExpiresAt { get; private set; }

    public string? NextKeyPrefix { get; private set; }

    [AuditIgnore]
    public byte[]? NextKeyHash { get; private set; }

    public DateTimeOffset? NextKeyExpiresAt { get; private set; }

    public ulong Version { get; private set; }

    public bool HasWorkingKey(DateTimeOffset now) => KeyExpiresAt > now;

    /// <summary>Only a device without a working key may enrol again; a blocked one never.</summary>
    public bool MayEnrol(DateTimeOffset now) => BlockedAt is null && !HasWorkingKey(now);

    public void EnrolAgain(string name, DateTimeOffset now) => (Name, EnrolledAt) = (name, now);

    public void OfferKey(string prefix, byte[] hash, DateTimeOffset expiresAt) =>
        (NextKeyPrefix, NextKeyHash, NextKeyExpiresAt) = (prefix, hash, expiresAt);

    public void Block(DateTimeOffset now)
    {
        BlockedAt ??= now;
        (KeyPrefix, KeyHash, KeyExpiresAt) = (null, null, null);
        (NextKeyPrefix, NextKeyHash, NextKeyExpiresAt) = (null, null, null);
    }
}
