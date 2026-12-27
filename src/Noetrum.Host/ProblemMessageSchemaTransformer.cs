using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Noetrum.Host;

/// <summary>
/// Marks a problem's <c>detail</c> as its message (validation problems only have a title), so exceptions in clients generated with Kiota (ours included) say
/// what went wrong.
/// </summary>
internal sealed class ProblemMessageSchemaTransformer : IOpenApiSchemaTransformer
{
    private const string Extension = "x-ms-primary-error-message";

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.JsonPropertyInfo is null
            && context.JsonTypeInfo.Type.IsAssignableTo(typeof(ProblemDetails))
            && schema.Properties?.TryGetValue(context.JsonTypeInfo.Type.IsAssignableTo(typeof(HttpValidationProblemDetails)) ? "title" : "detail", out var message) == true
            && message is OpenApiSchema concrete)
        {
            concrete.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            concrete.Extensions[Extension] = new JsonNodeExtension(true);
        }

        return Task.CompletedTask;
    }
}
