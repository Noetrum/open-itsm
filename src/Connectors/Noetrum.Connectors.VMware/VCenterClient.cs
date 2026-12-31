using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.VMware;

/// <summary>Signs in to vCenter's REST API for one run at a time.</summary>
internal sealed partial class VCenterClient(IHttpClientFactory httpClientFactory, IOptions<VMwareOptions> options, ILogger<VCenterClient> logger)
{
    public const string HttpClientName = "VMware";

    private const string SessionHeader = "vmware-api-session-id";
    private const string SessionPath = "api/session";

    // Versions write size_mib and size_MiB.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true };

    /// <summary>vCenter allows only so many sessions at once, so this one is ended rather than left to expire.</summary>
    public async Task<T> WithSessionAsync<T>(Func<VCenterSession, Task<T>> read, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        var session = new VCenterSession(this, http, await SignInAsync(http, cancellationToken));
        try
        {
            return await read(session);
        }
        finally
        {
            await SignOutAsync(http, session.Id);
        }
    }

    /// <returns>The answer, or null for one of the <paramref name="expected"/> errors.</returns>
    internal async Task<T?> GetAsync<T>(VCenterSession session, HttpClient http, string path, HttpStatusCode[] expected, CancellationToken cancellationToken)
        where T : class
    {
        for (var isRetry = false; ; isRetry = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(options.Value.Url!, path)) { Headers = { { SessionHeader, session.Id } } };
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken) ?? throw new InvalidDataException($"vCenter returned nothing for {path}.");
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && !isRetry)
            {
                // Sessions can end before a long run does.
                session.Id = await SignInAsync(http, cancellationToken);
                continue;
            }

            return expected.Contains(response.StatusCode) ? null : throw new HttpRequestException($"vCenter returned {(int)response.StatusCode} for {path}.", null, response.StatusCode);
        }
    }

    private async Task<string> SignInAsync(HttpClient http, CancellationToken cancellationToken)
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.Value.UserName}:{options.Value.Password}"));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.Value.Url!, SessionPath)) { Headers = { Authorization = new AuthenticationHeaderValue("Basic", credentials) } };
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Signing in to vCenter failed with {(int)response.StatusCode}. Check VMware:Url, UserName and Password.", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<string>(cancellationToken) is { Length: > 0 } id ? id : throw new InvalidDataException("Signing in to vCenter returned no session.");
    }

    private async Task SignOutAsync(HttpClient http, string session)
    {
        try
        {
            // Also when the run was cancelled, but not for long.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(options.Value.Url!, SessionPath)) { Headers = { { SessionHeader, session } } };
            using var response = await http.SendAsync(request, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // It expires by itself, and what was read is still good.
            LogSignOutFailed(logger, ex);
        }
    }

    [LoggerMessage(EventId = 540, Level = LogLevel.Warning, Message = "The vCenter session couldn't be ended and will expire by itself")]
    private static partial void LogSignOutFailed(ILogger logger, Exception exception);
}

internal sealed class VCenterSession(VCenterClient client, HttpClient http, string id)
{
    public string Id { get; set; } = id;

    public async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
        where T : class => (await client.GetAsync<T>(this, http, path, [], cancellationToken))!;

    /// <returns>Null for one of the <paramref name="expected"/> errors.</returns>
    public Task<T?> TryGetAsync<T>(string path, HttpStatusCode[] expected, CancellationToken cancellationToken)
        where T : class => client.GetAsync<T>(this, http, path, expected, cancellationToken);
}
