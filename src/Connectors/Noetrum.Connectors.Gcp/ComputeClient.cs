using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Noetrum.Connectors.Gcp;

/// <summary>Gives an access token that may read Compute Engine.</summary>
internal delegate Task<string> GcpTokenSource(CancellationToken cancellationToken);

/// <summary>Reads Compute Engine's API, waiting when it's throttled.</summary>
internal sealed partial class ComputeClient(IHttpClientFactory httpClientFactory, GcpTokenSource token, TimeProvider timeProvider, ILogger<ComputeClient> logger)
{
    public const string HttpClientName = "Gcp";
    public const int MaxAttempts = 5;

    private static readonly Uri Api = new("https://compute.googleapis.com/compute/v1/");
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <exception cref="InvalidDataException">Google left out instances it couldn't reach.</exception>
    public async Task<IReadOnlyList<GcpInstance>> GetInstancesAsync(string project, CancellationToken cancellationToken)
    {
        var instances = new List<GcpInstance>();
        string? pageToken = null;
        do
        {
            // Without returnPartialSuccess, which stays off, a zone that can't be read should be an error. The checks below make sure.
            var query = pageToken is null ? "?maxResults=500" : $"?maxResults=500&pageToken={Uri.EscapeDataString(pageToken)}";
            var page = await GetAsync<GcpInstanceList>($"projects/{project}/aggregated/instances{query}", cancellationToken)
                ?? throw new HttpRequestException($"Google Cloud has no project {project}.", null, HttpStatusCode.NotFound);
            var zones = page.Items ?? new Dictionary<string, GcpZone>();
            if (page.Unreachables is { Count: > 0 } || IsPartial(page.Warning) || zones.Values.Any(z => IsPartial(z.Warning)))
            {
                throw new InvalidDataException($"Google Cloud returned only part of the instances in {project}.");
            }

            instances.AddRange(zones.Values.SelectMany(z => z.Instances ?? []));
            pageToken = page.NextPageToken;
        }
        while (!string.IsNullOrEmpty(pageToken));

        return instances;
    }

    /// <returns>Null when Google no longer describes the type.</returns>
    public Task<GcpMachineType?> GetMachineTypeAsync(string project, string zone, string type, CancellationToken cancellationToken) =>
        GetAsync<GcpMachineType>($"projects/{project}/zones/{Uri.EscapeDataString(zone)}/machineTypes/{Uri.EscapeDataString(type)}", cancellationToken);

    private static bool IsPartial(GcpWarning? warning) => warning?.Code is "UNREACHABLE" or "PARTIAL_SUCCESS";

    /// <returns>Null when there's no such thing.</returns>
    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Api, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(cancellationToken));
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken) ?? throw new InvalidDataException("Google Cloud returned nothing.");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (attempt >= MaxAttempts || response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
            {
                throw new HttpRequestException($"Google Cloud returned {(int)response.StatusCode} for {path.Split('?')[0]}.", null, response.StatusCode);
            }

            var retryAfter = response.Headers.RetryAfter;
            var delay = retryAfter?.Delta ?? (retryAfter?.Date - timeProvider.GetUtcNow()) ?? DefaultRetryDelay;
            delay = TimeSpan.FromTicks(Math.Clamp(delay.Ticks, 0, MaxRetryDelay.Ticks));
            LogRetry(logger, (int)response.StatusCode, delay);
            await Task.Delay(delay, timeProvider, cancellationToken);
        }
    }

    [LoggerMessage(EventId = 581, Level = LogLevel.Warning, Message = "Google Cloud returned {Status}; trying again in {Delay}")]
    private static partial void LogRetry(ILogger logger, int status, TimeSpan delay);
}
