using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Noetrum.Host;

/// <summary>
/// When an enum is used both as nullable and non-nullable, the generator adds <c>null</c> to the one shared
/// component schema, which makes every non-nullable use look nullable too. Nullable uses already reference it
/// through <c>oneOf: [{type: null}, $ref]</c>, so the null value is removed from the shared enum.
/// </summary>
internal sealed class SharedEnumSchemaTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var schema in document.Components?.Schemas?.Values ?? [])
        {
            if (schema is OpenApiSchema { Enum: { Count: > 0 } values } concrete && values.Any(v => v is null))
            {
                concrete.Enum = [.. values.Where(v => v is not null)];
            }
        }

        return Task.CompletedTask;
    }
}
