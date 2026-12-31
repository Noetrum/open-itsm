using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// A registered integration: the only way a service principal (OAuth client-credentials token or API key)
/// gets Noetrum permissions. New clients hold none; a Security Admin grants them. Disabling a client stops
/// all of its tokens and keys at once.
/// </summary>
[Audited("integrations.client")]
public sealed class IntegrationClient
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int MaxPermissions = 50;

    public IntegrationClient(Guid id, string clientId, string name, string description, DateTimeOffset createdAt)
    {
        Id = id;
        ClientId = clientId;
        Name = name;
        Description = description;
        IsEnabled = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    /// <summary>The OAuth client (application) id its tokens carry in <c>azp</c>/<c>appid</c>/<c>client_id</c>, or a name for key-only clients.</summary>
    public string ClientId { get; private init; }

    public string Name { get; private set; }

    public string Description { get; private set; }

    public bool IsEnabled { get; private set; }

    /// <summary>Permission names, held at scope <c>All</c>.</summary>
    public List<string> Permissions { get; private set; } = [];

    /// <summary>Requests per minute, or null for the configured default.</summary>
    public int? RateLimitPerMinute { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public ulong Version { get; private set; }

    public void Update(string name, string description, bool isEnabled, int? rateLimitPerMinute, DateTimeOffset now)
    {
        Name = name;
        Description = description;
        IsEnabled = isEnabled;
        RateLimitPerMinute = rateLimitPerMinute;
        UpdatedAt = now;
    }

    public void SetPermissions(IEnumerable<string> permissions, DateTimeOffset now)
    {
        // A new list, so EF sees the change to the array column.
        Permissions = [.. permissions];
        UpdatedAt = now;
    }
}
