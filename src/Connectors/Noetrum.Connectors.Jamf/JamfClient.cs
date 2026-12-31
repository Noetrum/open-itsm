using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Jamf;

/// <summary>Reads lists from the Jamf Pro API.</summary>
internal sealed partial class JamfClient(IHttpClientFactory httpClientFactory, IOptions<JamfOptions> options, TimeProvider timeProvider, ILogger<JamfClient> logger)
{
    public const string HttpClientName = "Jamf";

    private const int PageSize = 100;

    private readonly OAuthApi _api = new(
        httpClientFactory,
        new OAuthApiSettings(
            "Jamf Pro", HttpClientName, new Uri(options.Value.Url!, "api/v1/oauth/token"), options.Value.ClientId, options.Value.ClientSecret,
            Scope: null, "Jamf:Url, ClientId and ClientSecret"),
        timeProvider, logger);

    /// <param name="path">With a query that sorts by <paramref name="id"/>.</param>
    /// <exception cref="InvalidDataException">The list isn't complete, or changed while it was read: pages are counted by number, so one device less makes the next page skip another.</exception>
    public async Task<List<T>> ReadAsync<T>(string path, Func<T, string?> id, CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        int? total = null;
        for (var page = 0; ; page++)
        {
            var url = new Uri(options.Value.Url!, $"{path}&page={page}&page-size={PageSize}");
            using var response = await _api.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
            var answer = await response.Content.ReadFromJsonAsync<JamfPage<T>>(cancellationToken);
            if (answer is not { TotalCount: { } count, Results: { } results } || (total ??= count) != count)
            {
                throw new InvalidDataException("Jamf Pro returned no usable page, or its list changed while it was read.");
            }

            rows.AddRange(results);
            if (rows.Count >= total || results.Count == 0)
            {
                break;
            }
        }

        if (rows.Count != total || rows.Select(id).Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.Ordinal).Count() != total)
        {
            throw new InvalidDataException("Jamf Pro returned only part of its list, or it changed while it was read.");
        }

        LogRead(logger, rows.Count, path[..path.IndexOf('?', StringComparison.Ordinal)]);
        return rows;
    }

    [LoggerMessage(EventId = 520, Level = LogLevel.Information, Message = "Read {Count} records from {Path}")]
    private static partial void LogRead(ILogger logger, int count, string path);

    private sealed record JamfPage<T>(int? TotalCount, List<T>? Results);
}
