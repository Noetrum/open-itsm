using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>
/// Reads Microsoft 365 mailboxes through Microsoft Graph with an app registration (client credentials). The app needs
/// the Mail.ReadWrite application permission, which an Exchange application access policy should limit to the
/// intake mailboxes.
/// </summary>
internal sealed partial class GraphMailboxClient(IHttpClientFactory httpClientFactory, TimeProvider timeProvider, ILogger<GraphMailboxClient> logger) : IMailboxClient
{
    public const string HttpClientName = "EmailIntake.Graph";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _tokens = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);

        // Graph only sorts on a property that's also in the filter, hence the always-true date condition.
        var query = string.Create(CultureInfo.InvariantCulture,
            $"users/{Uri.EscapeDataString(mailbox.Address)}/mailFolders/inbox/messages?$filter=receivedDateTime ge 1900-01-01T00:00:00Z and isRead eq false&$orderby=receivedDateTime asc&$top={max}&$select=id,internetMessageId,subject,from,body,internetMessageHeaders,receivedDateTime");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(mailbox.Graph.BaseUrl, query));
        request.Headers.Add("Prefer", "outlook.body-content-type=\"text\"");
        using var response = await SendAsync(mailbox, request, cancellationToken);
        var page = await response.Content.ReadFromJsonAsync<MessagePage>(Json, cancellationToken);
        var messages = (page?.Value ?? []).Where(m => !string.IsNullOrEmpty(m.Id)).Select(m => new MailboxMessage(
            m.Id!,
            m.InternetMessageId,
            m.From?.EmailAddress?.Address,
            m.Subject ?? string.Empty,
            m.Body?.Content ?? string.Empty,
            [.. (m.InternetMessageHeaders ?? []).Where(h => h.Name is not null).Select(h => new KeyValuePair<string, string>(h.Name!, h.Value ?? string.Empty))],
            m.ReceivedDateTime ?? timeProvider.GetUtcNow())).ToList();
        LogFetched(logger, mailbox.Key, messages.Count);
        return messages;
    }

    public async Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        using var request = new HttpRequestMessage(HttpMethod.Patch,
            new Uri(mailbox.Graph.BaseUrl, $"users/{Uri.EscapeDataString(mailbox.Address)}/messages/{Uri.EscapeDataString(providerId)}"))
        {
            Content = JsonContent.Create(new { isRead = true }),
        };
        using var response = await SendAsync(mailbox, request, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(MailboxOptions mailbox, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(mailbox, http, cancellationToken));
        var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            if (status == 401)
            {
                // The token may have been revoked early; get a fresh one next time.
                _tokens.TryRemove(TokenKey(mailbox), out _);
            }

            throw new HttpRequestException($"Microsoft Graph returned {status} for mailbox '{mailbox.Key}'.", null, (System.Net.HttpStatusCode)status);
        }

        return response;
    }

    private async Task<string> TokenAsync(MailboxOptions mailbox, HttpClient http, CancellationToken cancellationToken)
    {
        var key = TokenKey(mailbox);
        var now = timeProvider.GetUtcNow();
        if (_tokens.TryGetValue(key, out var cached) && cached.ExpiresAt > now)
        {
            return cached.Token;
        }

        var graph = mailbox.Graph;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = graph.ClientId,
            ["client_secret"] = graph.ClientSecret,
            ["scope"] = new Uri(graph.BaseUrl, "/.default").ToString(),
            ["grant_type"] = "client_credentials",
        });
        using var response = await http.PostAsync(new Uri(graph.Authority, $"{Uri.EscapeDataString(graph.TenantId)}/oauth2/v2.0/token"), form, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // The response body can echo request details; the status is enough to diagnose, and never logs the secret.
            throw new HttpRequestException($"Getting a Microsoft Graph token for mailbox '{mailbox.Key}' failed with {(int)response.StatusCode}.", null, response.StatusCode);
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(Json, cancellationToken);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            throw new HttpRequestException($"Microsoft Graph returned no token for mailbox '{mailbox.Key}'.");
        }

        // Renew a minute early so a token never expires mid-request.
        _tokens[key] = (token.AccessToken, now.AddSeconds(Math.Max(token.ExpiresIn - 60, 0)));
        LogToken(logger, mailbox.Key);
        return token.AccessToken;
    }

    private static string TokenKey(MailboxOptions mailbox) => $"{mailbox.Graph.Authority}|{mailbox.Graph.TenantId}|{mailbox.Graph.ClientId}";

    [LoggerMessage(EventId = 9000, Level = LogLevel.Debug, Message = "Fetched {Count} unread messages from mailbox {MailboxKey}")]
    private static partial void LogFetched(ILogger logger, string mailboxKey, int count);

    [LoggerMessage(EventId = 9001, Level = LogLevel.Debug, Message = "Got a Microsoft Graph token for mailbox {MailboxKey}")]
    private static partial void LogToken(ILogger logger, string mailboxKey);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record MessagePage(List<GraphMessage>? Value);

    private sealed record GraphMessage(
        string? Id, string? InternetMessageId, string? Subject, GraphRecipient? From, GraphBody? Body, List<GraphHeader>? InternetMessageHeaders, DateTimeOffset? ReceivedDateTime);

    private sealed record GraphRecipient(GraphEmailAddress? EmailAddress);

    private sealed record GraphEmailAddress(string? Name, string? Address);

    private sealed record GraphBody(string? ContentType, string? Content);

    private sealed record GraphHeader(string? Name, string? Value);
}
