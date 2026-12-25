using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Noetrum.Host;

/// <summary>
/// <see cref="JsonObject"/> (extension data, rule conditions, merge patches) is a free-form object.
/// Without this it's documented as a bare <c>object</c>, which generators read as "no properties".
/// </summary>
internal sealed class JsonObjectSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.JsonTypeInfo.Type == typeof(JsonObject))
        {
            schema.Type = JsonSchemaType.Object;
            schema.AdditionalPropertiesAllowed = true;
            schema.AdditionalProperties = new OpenApiSchema();
            schema.Description ??= "A JSON object with arbitrary properties.";
        }

        return Task.CompletedTask;
    }
}
