using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Noetrum.Connectors.Core;

/// <param name="Service">What the log and errors call it.</param>
/// <param name="Scope">Null for services that don't use scopes.</param>
/// <param name="Settings">The settings to check when signing in fails.</param>
internal sealed record OAuthApiSettings(string Service, string HttpClientName, Uri TokenUrl, string ClientId, string ClientSecret, string? Scope, string Settings);

/// <summary>
/// Calls an API that is signed in to with OAuth client credentials, waiting when it's throttled. For requests that only read, since they
/// can be sent more than once. Used by one run at a time.
/// </summary>
internal sealed partial class OAuthApi(IHttpClientFactory httpClientFactory, OAuthApiSettings settings, TimeProvider timeProvider, ILogger logger)
{
    public const int MaxAttempts = 5;

    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    private (string Value, DateTimeOffset RenewAt)? _token;

    /// <param name="create">Makes the request, once per attempt. It gets the access token, so it must be for the service itself.</param>
    /// <returns>A successful response.</returns>
    /// <exception cref="HttpRequestException">Any other answer, with its status.</exception>
    public async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> create, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(settings.HttpClientName);
        for (var attempt = 1; ; attempt++)
        {
            using var request = create();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(http, cancellationToken));
            var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var (status, retryAfter) = (response.StatusCode, response.Headers.RetryAfter);
            response.Dispose();
            if (status == HttpStatusCode.Unauthorized)
            {
                _token = null;
            }

            if (attempt >= MaxAttempts || status is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
            {
                throw new HttpRequestException($"{settings.Service} returned {(int)status}.", null, status);
            }

            var delay = retryAfter?.Delta ?? (retryAfter?.Date - timeProvider.GetUtcNow()) ?? DefaultRetryDelay;
            delay = TimeSpan.FromTicks(Math.Clamp(delay.Ticks, 0, MaxRetryDelay.Ticks));
            LogRetry(logger, settings.Service, (int)status, delay);
            await Task.Delay(delay, timeProvider, cancellationToken);
        }
    }

    private async Task<string> TokenAsync(HttpClient http, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_token is { } cached && cached.RenewAt > now)
        {
            return cached.Value;
        }

        var fields = new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret,
            ["grant_type"] = "client_credentials",
        };
        if (settings.Scope is not null)
        {
            fields["scope"] = settings.Scope;
        }

        using var form = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(settings.TokenUrl, form, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // The body can echo request details, so only the status is reported.
            throw new HttpRequestException($"Getting a token for {settings.Service} failed with {(int)response.StatusCode}. Check {settings.Settings}.", null, response.StatusCode);
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            throw new HttpRequestException($"Signing in to {settings.Service} returned no access token.");
        }

        // Renewed a minute early so it doesn't expire mid-request.
        _token = (token.AccessToken, now.AddSeconds(Math.Max(token.ExpiresIn - 60, 0)));
        return token.AccessToken;
    }

    [LoggerMessage(EventId = 121, Level = LogLevel.Warning, Message = "{Service} returned {Status}; trying again in {Delay}")]
    private static partial void LogRetry(ILogger logger, string service, int status, TimeSpan delay);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
