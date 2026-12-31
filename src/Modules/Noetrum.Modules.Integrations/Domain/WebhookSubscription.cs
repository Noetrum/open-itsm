using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// Sends an integration client's chosen events to its HTTPS endpoint, signed with a shared secret. Deliveries
/// only happen while the client is enabled and holds <c>events.read</c>.
/// </summary>
[Audited("integrations.webhook")]
public sealed class WebhookSubscription
{
    public const int NameMaxLength = 100;
    public const int UrlMaxLength = 2000;
    public const int SecretMaxLength = 500;

    public WebhookSubscription(Guid id, Guid integrationClientId, string name, string url, string secret, DateTimeOffset createdAt)
    {
        Id = id;
        IntegrationClientId = integrationClientId;
        Name = name;
        Url = url;
        Secret = secret;
        IsEnabled = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public Guid IntegrationClientId { get; private init; }

    public string Name { get; private set; }

    public string Url { get; private set; }

    public List<string> EventTypes { get; private set; } = [];

    /// <summary>Optional JSON Logic over the event (<c>type</c>, <c>subject</c>, <c>data</c>); deliver only when it holds.</summary>
    public JsonObject? Condition { get; private set; }

    public bool IsEnabled { get; private set; }

    /// <summary>
    /// The signing secret as <c>WebhookSecretProtector</c> stores it: encrypted, or plain (<c>whsec_…</c>) until the
    /// first start of a version that encrypts it. Never audited or returned after creation.
    /// </summary>
    [AuditIgnore]
    public string Secret { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public ulong Version { get; private set; }

    public void Update(string name, string url, IEnumerable<string> eventTypes, JsonObject? condition, bool isEnabled, DateTimeOffset now)
    {
        Name = name;
        Url = url;
        EventTypes = [.. eventTypes];
        Condition = condition;
        IsEnabled = isEnabled;
        UpdatedAt = now;
    }

    public void RotateSecret(string secret, DateTimeOffset now)
    {
        Secret = secret;
        UpdatedAt = now;
    }
}
