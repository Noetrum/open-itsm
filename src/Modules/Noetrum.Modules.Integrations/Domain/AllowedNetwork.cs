using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// An address range an integration client (service principal) may call the API from. Stored as canonical
/// CIDR text, e.g. <c>203.0.113.0/24</c>. A client with no ranges can't call the API at all.
/// </summary>
[Audited("integrations.allowed_network")]
public sealed class AllowedNetwork(Guid id, string clientId, string network, string description, DateTimeOffset createdAt)
{
    public const int ClientIdMaxLength = 255;
    public const int NetworkMaxLength = 50;
    public const int DescriptionMaxLength = 200;

    public Guid Id { get; private init; } = id;

    public string ClientId { get; private init; } = clientId;

    public string Network { get; private init; } = network;

    public string Description { get; private init; } = description;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
