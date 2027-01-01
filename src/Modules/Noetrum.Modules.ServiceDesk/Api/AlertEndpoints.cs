using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class AlertEndpoints
{
    /// <summary>Alert payloads are small; this bounds what an integration (or a stolen key) can make the server buffer.</summary>
    public const long MaxBodyBytes = 1024 * 1024;

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };

    // A repeated property is refused while parsing; otherwise it's only found when the object is first used, as a server failure.
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 32, AllowDuplicateProperties = false };

    public static async Task<Results<Ok<AlertIngestResult>, ValidationProblem, ProblemHttpResult>> Ingest(
        string format, string? type, string? resolutionCode, HttpRequest request, WorkItemService service, ICurrentCaller currentCaller,
        CancellationToken cancellationToken)
    {
        // Only integrations send alerts; refuse people before reading (up to 1 MB of) the body. The service checks again.
        if (!(await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: "Alerts come from integrations: call with an integration client's token or API key.");
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: $"Alert payloads are at most {MaxBodyBytes} bytes.");
        }

        // Read at most one byte past the limit ourselves, so the cap holds for chunked bodies and on any server.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: $"Alert payloads are at most {MaxBodyBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        JsonObject? payload;
        try
        {
            payload = JsonNode.Parse(buffer, NodeOptions, DocumentOptions) as JsonObject;
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["Send the alert as a JSON object, with each property once."] });
        }

        var result = await service.IngestAlertsAsync(format, type ?? "incident", resolutionCode, payload, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<AlertIngestResult>>(result.Error ?? WorkItemError.NotFound);
    }
}
