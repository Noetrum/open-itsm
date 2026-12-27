using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Entra;

/// <summary>Reads users, their managers and group members from Microsoft Graph with client credentials.</summary>
internal sealed partial class GraphDirectoryClient(
    IHttpClientFactory httpClientFactory, IOptions<EntraOptions> options, TimeProvider timeProvider, ILogger<GraphDirectoryClient> logger)
{
    public const string HttpClientName = "Entra.Graph";
    public const int MaxAttempts = 5;

    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly EntraOptions _options = options.Value;
    private (string Value, DateTimeOffset RenewAt)? _token;

    public async Task<IReadOnlyList<EntraUser>> GetUsersAsync(CancellationToken cancellationToken)
    {
        var users = await ReadAllAsync<GraphUser>(
            "users?$select=id,displayName,mail,accountEnabled,userType&$expand=manager($select=id)&$top=999", cancellationToken);
        LogRead(logger, users.Count, "users");
        return [.. users.Select(u => new EntraUser(
            u.Id,
            u.DisplayName,
            u.Mail,
            // Guessing would either lock people out or keep leavers' access.
            u.AccountEnabled ?? throw new InvalidOperationException("Microsoft Graph didn't say which accounts are enabled. Grant the app registration User.Read.All."),
            IsGuest: string.Equals(u.UserType, "Guest", StringComparison.OrdinalIgnoreCase),
            u.Manager?.Id))];
    }

    /// <summary>Ids of the users in a group, directly or through nested groups; null when the group doesn't exist.</summary>
    public async Task<IReadOnlySet<string>?> GetGroupMemberIdsAsync(string groupId, CancellationToken cancellationToken)
    {
        // Filtering members to users is an "advanced query", which needs $count and the ConsistencyLevel header.
        List<GraphReference> members;
        try
        {
            members = await ReadAllAsync<GraphReference>(
                $"groups/{Uri.EscapeDataString(groupId)}/transitiveMembers/microsoft.graph.user?$select=id&$count=true&$top=999", cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        LogRead(logger, members.Count, "group members");
        return members.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<List<T>> ReadAllAsync<T>(string path, CancellationToken cancellationToken)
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

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(http, cancellationToken));
            request.Headers.Add("ConsistencyLevel", "eventual");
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
                throw new HttpRequestException($"Microsoft Graph returned {(int)status}.", null, status);
            }

            var delay = retryAfter?.Delta ?? (retryAfter?.Date - timeProvider.GetUtcNow()) ?? DefaultRetryDelay;
            delay = TimeSpan.FromTicks(Math.Clamp(delay.Ticks, 0, MaxRetryDelay.Ticks));
            LogRetry(logger, (int)status, delay);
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

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
            ["scope"] = new Uri(_options.GraphBaseUrl, "/.default").ToString(),
            ["grant_type"] = "client_credentials",
        });
        using var response = await http.PostAsync(new Uri(_options.Authority, $"{Uri.EscapeDataString(_options.TenantId)}/oauth2/v2.0/token"), form, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // The body can echo request details, so only the status is reported.
            throw new HttpRequestException($"Getting a Microsoft Graph token failed with {(int)response.StatusCode}. Check Entra:TenantId, ClientId and ClientSecret.", null, response.StatusCode);
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(Json, cancellationToken);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            throw new HttpRequestException("Microsoft Entra returned no access token.");
        }

        // Renewed a minute early so it doesn't expire mid-request.
        _token = (token.AccessToken, now.AddSeconds(Math.Max(token.ExpiresIn - 60, 0)));
        return token.AccessToken;
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Read {Count} {Kind} from Microsoft Graph")]
    private static partial void LogRead(ILogger logger, int count, string kind);

    [LoggerMessage(EventId = 101, Level = LogLevel.Warning, Message = "Microsoft Graph returned {Status}; trying again in {Delay}")]
    private static partial void LogRetry(ILogger logger, int status, TimeSpan delay);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record Page<T>(List<T>? Value, [property: JsonPropertyName("@odata.nextLink")] Uri? NextLink);

    private sealed record GraphReference(string Id);

    private sealed record GraphUser(string Id, string? DisplayName, string? Mail, bool? AccountEnabled, string? UserType, GraphReference? Manager);
}

/// <param name="Id">The object id, which is the <c>oid</c> claim in the user's tokens.</param>
internal sealed record EntraUser(string Id, string? DisplayName, string? Mail, bool IsEnabled, bool IsGuest, string? ManagerId);
