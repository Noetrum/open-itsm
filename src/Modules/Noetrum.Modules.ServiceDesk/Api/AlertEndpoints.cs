using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class AlertEndpoints
{
    /// <summary>Alert payloads are small; this bounds what an integration (or a stolen key) can make the server buffer.</summary>
    public const long MaxBodyBytes = 1024 * 1024;

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 32 };

    public static async Task<Results<Ok<AlertIngestResult>, ValidationProblem, ProblemHttpResult>> Ingest(
        string format, string? type, string? resolutionCode, HttpRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: $"Alert payloads are at most {MaxBodyBytes} bytes.");
        }

        // Covers chunked bodies with no Content-Length: reading past the limit fails.
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxBodyBytes;
        }

        JsonObject? payload;
        try
        {
            payload = await JsonNode.ParseAsync(request.Body, NodeOptions, DocumentOptions, cancellationToken) as JsonObject;
        }
        catch (JsonException)
        {
            payload = null;
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: $"Alert payloads are at most {MaxBodyBytes} bytes.");
        }

        if (payload is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["Send the alert as a JSON object."] });
        }

        var result = await service.IngestAlertsAsync(format, type ?? "incident", resolutionCode, payload, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<AlertIngestResult>>(result.Error ?? WorkItemError.NotFound);
    }
}
