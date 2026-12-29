using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Noetrum.Api.Conventions.Idempotency;
using Noetrum.Authorization;

namespace Noetrum.Host;

/// <summary>Documents the optional <c>Idempotency-Key</c> header on every POST under the API.</summary>
internal sealed class IdempotencyKeyOperationTransformer : IOpenApiOperationTransformer
{
    private const string ReplayDescription =
        "Makes the request safe to retry. Repeats with the same key and body within 24 hours return the original response " +
        "with `Idempotent-Replayed: true`; reusing a key for a different request returns 422.";

    private const string SecretDescription =
        "Makes the request safe to retry. The response holds a secret, so it isn't stored: once the request has succeeded, repeats with the " +
        "same key and body within 24 hours return 409. Reusing a key for a different request returns 422.";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var description = context.Description;
        if (!string.Equals(description.HttpMethod, HttpMethods.Post, StringComparison.OrdinalIgnoreCase) ||
            description.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) != true)
        {
            return Task.CompletedTask;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyHeaders.Key,
            In = ParameterLocation.Header,
            Required = false,
            Description = description.ActionDescriptor.EndpointMetadata.OfType<ReturnsSecretMetadata>().Any() ? SecretDescription : ReplayDescription,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = IdempotencyRecord.KeyMaxLength },
        });
        return Task.CompletedTask;
    }
}
