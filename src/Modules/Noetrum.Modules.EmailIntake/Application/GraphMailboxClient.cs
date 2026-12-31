using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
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

    /// <summary>Largest body-plus-headers response read for one message; bigger messages are refused unread.</summary>
    public const int MaxMessageBytes = 4 * 1024 * 1024;

    public async Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);

        // The list carries small fields only; each body is fetched on its own, under a size limit.
        // Graph only sorts on a property that's also in the filter, hence the always-true date condition.
        var query = string.Create(CultureInfo.InvariantCulture,
            $"{MailboxPath(mailbox)}/mailFolders/inbox/messages?$filter=receivedDateTime ge 1900-01-01T00:00:00Z and isRead eq false&$orderby=receivedDateTime asc&$top={max}&$select=id,internetMessageId,subject,from,receivedDateTime");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Settings(mailbox).BaseUrl, query));
        using var response = await SendAsync(mailbox, request, cancellationToken);
        var page = await ReadLimitedAsync<MessagePage>(response, MaxMessageBytes, cancellationToken)
            ?? throw new HttpRequestException($"Microsoft Graph returned an oversized message list for mailbox '{mailbox.Key}'.");

        var messages = new List<MailboxMessage>();
        foreach (var listed in (page.Value ?? []).Where(m => !string.IsNullOrEmpty(m.Id)).Take(max))
        {
            using var detailRequest = new HttpRequestMessage(HttpMethod.Get,
                new Uri(Settings(mailbox).BaseUrl, $"{MailboxPath(mailbox)}/messages/{Uri.EscapeDataString(listed.Id!)}?$select=body,internetMessageHeaders"));
            detailRequest.Headers.Add("Prefer", "outlook.body-content-type=\"text\"");
            using var detailResponse = await SendAsync(mailbox, detailRequest, cancellationToken);
            var detail = await ReadLimitedAsync<GraphMessage>(detailResponse, MaxMessageBytes, cancellationToken);
            if (detail is null)
            {
                LogTooLarge(logger, mailbox.Key);
            }

            messages.Add(new MailboxMessage(
                listed.Id!,
                listed.InternetMessageId,
                listed.From?.EmailAddress?.Address,
                listed.Subject ?? string.Empty,
                detail?.Body?.Content ?? string.Empty,
                [.. (detail?.InternetMessageHeaders ?? []).Where(h => h.Name is not null).Select(h => new KeyValuePair<string, string>(h.Name!, h.Value ?? string.Empty))],
                listed.ReceivedDateTime ?? timeProvider.GetUtcNow(),
                TooLarge: detail is null));
        }

        LogFetched(logger, mailbox.Key, messages.Count);
        return messages;
    }

    public async IAsyncEnumerable<MailboxFile> ReadFilesAsync(
        MailboxOptions mailbox, string providerId, int maxBytes, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        var path = $"{MailboxPath(mailbox)}/messages/{Uri.EscapeDataString(providerId)}/attachments";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Settings(mailbox).BaseUrl, $"{path}?$select=id,name,contentType,size,isInline"));
        using var response = await SendAsync(mailbox, request, cancellationToken);
        var page = await ReadLimitedAsync<AttachmentPage>(response, MaxMessageBytes, cancellationToken)
            ?? throw new HttpRequestException($"Microsoft Graph returned an oversized attachment list for mailbox '{mailbox.Key}'.");

        foreach (var listed in (page.Value ?? []).Where(a => !string.IsNullOrEmpty(a.Id)))
        {
            // Links to files in OneDrive have no contents here. Attached messages do: the message as an .eml file.
            var isMessage = listed.Type == "#microsoft.graph.itemAttachment";
            if ((!isMessage && listed.Type != "#microsoft.graph.fileAttachment") || IntakeRules.IsDecoration(listed.IsInline, listed.ContentType, listed.Size))
            {
                continue;
            }

            var name = isMessage ? $"{listed.Name}.eml" : listed.Name ?? string.Empty;
            using var fileRequest = new HttpRequestMessage(HttpMethod.Get, new Uri(Settings(mailbox).BaseUrl, $"{path}/{Uri.EscapeDataString(listed.Id!)}/$value"));
            using var fileResponse = await SendAsync(mailbox, fileRequest, cancellationToken);
            yield return new MailboxFile(name, await ReadBytesAsync(fileResponse, maxBytes, cancellationToken));
        }
    }

    public async Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        using var request = new HttpRequestMessage(HttpMethod.Patch,
            new Uri(Settings(mailbox).BaseUrl, $"{MailboxPath(mailbox)}/messages/{Uri.EscapeDataString(providerId)}"))
        {
            Content = JsonContent.Create(new { isRead = true }),
        };
        using var response = await SendAsync(mailbox, request, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(MailboxOptions mailbox, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(mailbox, http, cancellationToken));

        // Immutable ids don't change when a message moves, so the processing log's key stays valid.
        request.Headers.Add("Prefer", "IdType=\"ImmutableId\"");
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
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

        var graph = Settings(mailbox);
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

    private static string MailboxPath(MailboxOptions mailbox) => $"users/{Uri.EscapeDataString(mailbox.Address.Trim())}";

    /// <summary>Reads a JSON response of at most <paramref name="maxBytes"/>; null when it's bigger.</summary>
    private static async Task<T?> ReadLimitedAsync<T>(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
        where T : class =>
        await ReadBytesAsync(response, maxBytes, cancellationToken) is { } json ? JsonSerializer.Deserialize<T>(json, Json) : null;

    /// <summary>Reads a response of at most <paramref name="maxBytes"/>; null when it's bigger.</summary>
    private static async Task<byte[]?> ReadBytesAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string TokenKey(MailboxOptions mailbox)
    {
        var graph = Settings(mailbox);
        return $"{graph.Authority}|{graph.TenantId}|{graph.ClientId}";
    }

    private static GraphMailboxOptions Settings(MailboxOptions mailbox) =>
        mailbox.Graph ?? throw new InvalidOperationException($"Mailbox '{mailbox.Key}' has no Graph settings.");

    [LoggerMessage(EventId = 11000, Level = LogLevel.Debug, Message = "Fetched {Count} unread messages from mailbox {MailboxKey}")]
    private static partial void LogFetched(ILogger logger, string mailboxKey, int count);

    [LoggerMessage(EventId = 11001, Level = LogLevel.Debug, Message = "Got a Microsoft Graph token for mailbox {MailboxKey}")]
    private static partial void LogToken(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 11002, Level = LogLevel.Warning, Message = "A message in mailbox {MailboxKey} is over the size limit; it will be refused unread")]
    private static partial void LogTooLarge(ILogger logger, string mailboxKey);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record MessagePage(List<GraphMessage>? Value);

    private sealed record AttachmentPage(List<GraphAttachment>? Value);

    private sealed record GraphAttachment(
        [property: JsonPropertyName("@odata.type")] string? Type, string? Id, string? Name, string? ContentType, long Size, bool IsInline);

    private sealed record GraphMessage(
        string? Id, string? InternetMessageId, string? Subject, GraphRecipient? From, GraphBody? Body, List<GraphHeader>? InternetMessageHeaders, DateTimeOffset? ReceivedDateTime);

    private sealed record GraphRecipient(GraphEmailAddress? EmailAddress);

    private sealed record GraphEmailAddress(string? Name, string? Address);

    private sealed record GraphBody(string? ContentType, string? Content);

    private sealed record GraphHeader(string? Name, string? Value);
}
