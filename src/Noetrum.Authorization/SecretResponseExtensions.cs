using Microsoft.AspNetCore.Builder;

namespace Noetrum.Authorization;

/// <summary>Marks an endpoint whose successful response holds a secret that is shown once, so nothing may store that response.</summary>
public sealed class ReturnsSecretMetadata;

public static class SecretResponseExtensions
{
    /// <summary>
    /// Declares that a successful response holds a secret. With an <c>Idempotency-Key</c>, only the outcome is
    /// remembered, never the body: a repeat gets 409 instead of the secret.
    /// </summary>
    public static TBuilder ReturnsSecret<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new ReturnsSecretMetadata());
}
