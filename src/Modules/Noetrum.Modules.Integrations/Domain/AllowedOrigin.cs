using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>A website allowed to call the API from a browser (CORS). Stored in canonical form, e.g. <c>https://portal.example.com</c>.</summary>
[Audited("integrations.allowed_origin")]
public sealed class AllowedOrigin(Guid id, string origin, string description, DateTimeOffset createdAt)
{
    public const int OriginMaxLength = 300;
    public const int DescriptionMaxLength = 200;

    public Guid Id { get; private init; } = id;

    public string Origin { get; private init; } = origin;

    public string Description { get; private init; } = description;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
