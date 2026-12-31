using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.EmailIntake.Application;

namespace Noetrum.Modules.EmailIntake.Tests;

public sealed class GraphMailboxClientTests : IDisposable
{
    private readonly FakeGraph _graph = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));

    private static readonly MailboxOptions Mailbox = new()
    {
        Key = "desk",
        Address = "service desk@contoso.com",
        Graph = new GraphMailboxOptions { TenantId = "tenant-1", ClientId = "client-1", ClientSecret = "s3cr3t-value" },
    };

    public void Dispose() => _graph.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GraphMailboxClient Client() => new(new Factory(_graph), _time, NullLogger<GraphMailboxClient>.Instance);

    [Fact]
    public async Task Fetches_unread_mail_as_text_with_headers_and_reuses_the_token()
    {
        _graph.Messages = """
            {"value": [{
              "id": "AAMk1", "internetMessageId": "<m1@contoso.com>", "subject": "Printer jam",
              "from": {"emailAddress": {"name": "Pat", "address": "pat@contoso.com"}},
              "receivedDateTime": "2026-12-25T08:59:00Z"
            }, {"subject": "no id is skipped"}]}
            """;
        _graph.Details["AAMk1"] = """
            {"body": {"contentType": "text", "content": "It jams."},
             "internetMessageHeaders": [{"name": "Authentication-Results", "value": "dmarc=pass header.from=contoso.com"}, {"name": "Received", "value": "x"}]}
            """;
        var client = Client();

        var messages = await client.FetchUnreadAsync(Mailbox, 10, Ct);
        await client.FetchUnreadAsync(Mailbox, 10, Ct);

        var message = Assert.Single(messages);
        Assert.Equal(("AAMk1", "<m1@contoso.com>", "pat@contoso.com", "Printer jam", "It jams."), (message.ProviderId, message.InternetMessageId, message.From, message.Subject, message.Body));
        Assert.Equal(["Authentication-Results", "Received"], message.Headers.Select(h => h.Key));
        Assert.Equal(1, _graph.TokenRequests);
        var list = _graph.Requests.First(r => r.Method == HttpMethod.Get);
        Assert.Equal("Bearer token-1", list.Authorization);
        Assert.Contains("/v1.0/users/service%20desk%40contoso.com/mailFolders/inbox/messages?", list.Url, StringComparison.Ordinal);
        Assert.Contains("isRead%20eq%20false", list.Url.Replace(" ", "%20", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("$top=10", list.Url, StringComparison.Ordinal);
        Assert.DoesNotContain("body", list.Url, StringComparison.Ordinal);
        Assert.Contains("IdType=\"ImmutableId\"", list.Prefer, StringComparison.Ordinal);
        var detail = _graph.Requests.First(r => r.Url.Contains("/messages/AAMk1?", StringComparison.Ordinal));
        Assert.Contains("$select=body,internetMessageHeaders", detail.Url, StringComparison.Ordinal);
        Assert.Contains("outlook.body-content-type=\"text\"", detail.Prefer, StringComparison.Ordinal);
        Assert.Contains("IdType=\"ImmutableId\"", detail.Prefer, StringComparison.Ordinal);
        Assert.Contains("client_secret=s3cr3t-value", _graph.TokenBody, StringComparison.Ordinal);
        Assert.Contains("scope=https%3A%2F%2Fgraph.microsoft.com%2F.default", _graph.TokenBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tokens_are_renewed_before_they_expire()
    {
        _graph.Messages = """{"value": []}""";
        var client = Client();
        await client.FetchUnreadAsync(Mailbox, 5, Ct);
        _time.Advance(TimeSpan.FromMinutes(59));
        await client.FetchUnreadAsync(Mailbox, 5, Ct);
        Assert.Equal(2, _graph.TokenRequests);
    }

    [Fact]
    public async Task Oversized_messages_are_returned_unread_and_flagged()
    {
        _graph.Messages = """{"value": [{"id": "big", "subject": "Huge", "from": {"emailAddress": {"address": "pat@contoso.com"}}}, {"id": "small", "subject": "Fine"}]}""";
        _graph.Details["big"] = "{\"body\": {\"content\": \"" + new string('x', GraphMailboxClient.MaxMessageBytes) + "\"}}";
        _graph.Details["small"] = """{"body": {"content": "ok"}}""";

        var messages = await Client().FetchUnreadAsync(Mailbox, 10, Ct);

        Assert.Equal([("big", true, "", "pat@contoso.com"), ("small", false, "ok", null)], messages.Select(m => (m.ProviderId, m.TooLarge, m.Body, m.From)));
    }

    [Fact]
    public async Task Reads_files_but_not_links_signature_pictures_or_what_is_too_large()
    {
        _graph.Details["AAMk1/attachments"] = """
            {"value": [
              {"@odata.type": "#microsoft.graph.fileAttachment", "id": "a1", "name": "log.txt", "contentType": "text/plain", "size": 3, "isInline": false},
              {"@odata.type": "#microsoft.graph.fileAttachment", "id": "a2", "name": "logo.png", "contentType": "image/png", "size": 900, "isInline": true},
              {"@odata.type": "#microsoft.graph.fileAttachment", "id": "a3", "name": "screen.png", "contentType": "image/png", "size": 90000, "isInline": true},
              {"@odata.type": "#microsoft.graph.referenceAttachment", "id": "a4", "name": "OneDrive"},
              {"@odata.type": "#microsoft.graph.itemAttachment", "id": "a5", "name": "Old mail", "size": 5}
            ]}
            """;
        _graph.Details["AAMk1/attachments/a1/$value"] = "abc";
        _graph.Details["AAMk1/attachments/a3/$value"] = new string('x', 101);
        _graph.Details["AAMk1/attachments/a5/$value"] = "From:";

        var files = await Client().ReadFilesAsync(Mailbox, "AAMk1", 100, Ct).ToListAsync(Ct);

        Assert.Equal([("log.txt", "abc"), ("screen.png", null), ("Old mail.eml", "From:")], files.Select(f => (f.Name, f.Content is null ? null : Encoding.UTF8.GetString(f.Content))));
        Assert.DoesNotContain(_graph.Requests, r => r.Url.Contains("/a2/", StringComparison.Ordinal) || r.Url.Contains("/a4/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Marks_messages_read()
    {
        await Client().MarkReadAsync(Mailbox, "AAMk/1=", Ct);

        var patch = Assert.Single(_graph.Requests, r => r.Method == HttpMethod.Patch);
        Assert.EndsWith("/users/service%20desk%40contoso.com/messages/AAMk%2F1%3D", patch.Url, StringComparison.Ordinal);
        Assert.Equal("""{"isRead":true}""", patch.Body);
    }

    [Fact]
    public async Task Failures_never_reveal_the_secret()
    {
        _graph.TokenStatus = HttpStatusCode.Unauthorized;
        var tokenFailure = await Assert.ThrowsAsync<HttpRequestException>(() => Client().FetchUnreadAsync(Mailbox, 5, Ct));
        Assert.DoesNotContain("s3cr3t", tokenFailure.Message, StringComparison.Ordinal);

        _graph.TokenStatus = HttpStatusCode.OK;
        _graph.MessagesStatus = HttpStatusCode.Forbidden;
        var readFailure = await Assert.ThrowsAsync<HttpRequestException>(() => Client().FetchUnreadAsync(Mailbox, 5, Ct));
        Assert.Equal(HttpStatusCode.Forbidden, readFailure.StatusCode);
    }

    private sealed record Seen(HttpMethod Method, string Url, string? Authorization, string Prefer, string Body);

    private sealed class FakeGraph : HttpMessageHandler
    {
        public string Messages { get; set; } = """{"value": []}""";

        public Dictionary<string, string> Details { get; } = new(StringComparer.Ordinal);

        public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode MessagesStatus { get; set; } = HttpStatusCode.OK;

        public int TokenRequests { get; private set; }

        public string TokenBody { get; private set; } = string.Empty;

        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var url = request.RequestUri!.ToString();
            if (url == "https://login.microsoftonline.com/tenant-1/oauth2/v2.0/token")
            {
                TokenRequests++;
                TokenBody = body;
                return Json(TokenStatus, $$"""{"access_token": "token-{{TokenRequests}}", "expires_in": 3599, "error_description": "bad secret s3cr3t-value"}""");
            }

            Requests.Add(new Seen(request.Method, request.RequestUri.AbsoluteUri, request.Headers.Authorization?.ToString(), string.Join(",", request.Headers.TryGetValues("Prefer", out var p) ? p : []), body));
            if (request.Method != HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            var detail = request.RequestUri.AbsolutePath.Split("/messages/");
            return detail.Length == 2 ? Json(HttpStatusCode.OK, Details.GetValueOrDefault(Uri.UnescapeDataString(detail[1]), "{}")) : Json(MessagesStatus, Messages);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
