using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Azure;

/// <summary>Queries Azure Resource Graph, which answers for every subscription at once. It has no way to change anything.</summary>
internal sealed partial class ResourceGraphClient(IHttpClientFactory httpClientFactory, IOptions<AzureOptions> options, TimeProvider timeProvider, ILogger<ResourceGraphClient> logger)
{
    public const string HttpClientName = "Azure";

    private const int PageSize = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly OAuthApi _api = new(
        httpClientFactory,
        new OAuthApiSettings(
            "Azure Resource Graph", HttpClientName, new Uri(options.Value.Authority, $"{options.Value.TenantId}/oauth2/v2.0/token"), options.Value.ClientId, options.Value.ClientSecret,
            new Uri(options.Value.ManagementUrl, "/.default").ToString(), "Azure:TenantId, ClientId and ClientSecret"),
        timeProvider, logger);

    /// <param name="query">Must sort by something unique, or pages could repeat and skip rows, and return a column that isn't dynamic.</param>
    /// <exception cref="InvalidDataException">Azure left rows out.</exception>
    public async Task<List<T>> QueryAsync<T>(string query, CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        string? skipToken = null;
        do
        {
            var page = await ReadPageAsync(query, skipToken, cancellationToken);
            rows.AddRange(page["data"]?.Deserialize<List<T>>(Json) ?? throw new InvalidDataException("Azure Resource Graph returned a page without data."));
            skipToken = (string?)page["$skipToken"];
            if (string.IsNullOrEmpty(skipToken) && (string.Equals(page["resultTruncated"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase) || (long?)page["totalRecords"] > rows.Count))
            {
                throw new InvalidDataException("Azure Resource Graph returned only part of the answer.");
            }
        }
        while (!string.IsNullOrEmpty(skipToken));

        LogRead(logger, rows.Count);
        return rows;
    }

    private async Task<JsonObject> ReadPageAsync(string query, string? skipToken, CancellationToken cancellationToken)
    {
        // Partial scopes are refused by default: a tenant with too many subscriptions is an error rather than a shorter list.
        var parameters = new JsonObject { ["resultFormat"] = "objectArray", ["$top"] = PageSize };
        if (skipToken is not null)
        {
            parameters["$skipToken"] = skipToken;
        }

        var body = new JsonObject { ["query"] = query, ["options"] = parameters };
        if (options.Value.Subscriptions.Count > 0)
        {
            body["subscriptions"] = new JsonArray([.. options.Value.Subscriptions]);
        }

        using var response = await _api.SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, new Uri(options.Value.ManagementUrl, "providers/Microsoft.ResourceGraph/resources?api-version=2022-10-01")) { Content = JsonContent.Create(body) },
            cancellationToken);
        return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken) ?? throw new InvalidDataException("Azure Resource Graph returned nothing.");
    }

    [LoggerMessage(EventId = 500, Level = LogLevel.Information, Message = "Read {Count} rows from Azure Resource Graph")]
    private static partial void LogRead(ILogger logger, int count);
}
