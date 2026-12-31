using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Graph;

/// <summary>Reads collections from Microsoft Graph with client credentials, waiting when it's throttled.</summary>
internal abstract partial class GraphClient(IHttpClientFactory httpClientFactory, TenantOptions options, TimeProvider timeProvider, ILogger logger)
{
    public const string HttpClientName = "Entra.Graph";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TenantOptions _options = options;
    private readonly OAuthApi _api = new(
        httpClientFactory,
        new OAuthApiSettings(
            "Microsoft Graph", HttpClientName, options.TokenUrl, options.ClientId, options.ClientSecret,
            new Uri(options.GraphBaseUrl, "/.default").ToString(), "Entra:TenantId, ClientId and ClientSecret"),
        timeProvider, logger);

    protected async Task<List<T>> ReadAllAsync<T>(string path, CancellationToken cancellationToken)
    {
        var all = new List<T>();
        var next = new Uri(_options.GraphBaseUrl, path);
        while (next is not null)
        {
            using var response = await SendAsync(next, cancellationToken);
            var page = await response.Content.ReadFromJsonAsync<Page<T>>(Json, cancellationToken);
            all.AddRange(page?.Value ?? throw new HttpRequestException("Microsoft Graph returned a page without values."));
            next = page.NextLink;

            // The next request carries the access token, so it only goes where this one did.
            if (next is not null && Uri.Compare(next, _options.GraphBaseUrl, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            {
                throw new HttpRequestException("Microsoft Graph's next page is on another server; stopped reading.");
            }
        }

        return all;
    }

    private Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken) => _api.SendAsync(
        () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("ConsistencyLevel", "eventual");
            return request;
        },
        cancellationToken);

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Read {Count} {Kind} from Microsoft Graph")]
    protected static partial void LogRead(ILogger logger, int count, string kind);

    private sealed record Page<T>(List<T>? Value, [property: JsonPropertyName("@odata.nextLink")] Uri? NextLink);
}
