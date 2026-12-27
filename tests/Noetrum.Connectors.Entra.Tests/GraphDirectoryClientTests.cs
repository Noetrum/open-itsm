using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Noetrum.Connectors.Entra.Tests;

public sealed class GraphDirectoryClientTests : IDisposable
{
    private const string Token = """{"access_token":"graph-token","expires_in":3600}""";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero)) { AutoAdvanceAmount = TimeSpan.Zero };
    private readonly FakeGraph _graph = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _graph.Dispose();

    private GraphDirectoryClient Client() => new(_graph, Options.Create(new EntraOptions
    {
        TenantId = "11111111-1111-1111-1111-111111111111",
        ClientId = "app",
        ClientSecret = "secret",
    }), _time, NullLogger<GraphDirectoryClient>.Instance);

    [Fact]
    public async Task Reads_every_page_with_one_token()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """
            {"@odata.nextLink":"https://graph.microsoft.com/v1.0/users?$skiptoken=2",
             "value":[{"id":"a","displayName":"Ann","mail":"ann@example.test","accountEnabled":true,"userType":"Member","manager":{"id":"b"}}]}
            """));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """{"value":[{"id":"b","displayName":"Bo","mail":null,"accountEnabled":false,"userType":"Guest"}]}"""));

        var users = await Client().GetUsersAsync(Ct);

        Assert.Equal([new EntraUser("a", "Ann", "ann@example.test", true, false, "b"), new EntraUser("b", "Bo", null, false, true, null)], users);
        Assert.Equal("https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/oauth2/v2.0/token", _graph.Requests[0].Url);
        Assert.All(_graph.Requests.Skip(1), r => Assert.Equal("Bearer graph-token", r.Authorization));
        Assert.Equal(3, _graph.Requests.Count);
    }

    [Fact]
    public async Task The_token_never_goes_to_another_server()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """{"@odata.nextLink":"https://evil.example/v1.0/users","value":[]}"""));

        await Assert.ThrowsAsync<HttpRequestException>(() => Client().GetUsersAsync(Ct));
        Assert.DoesNotContain(_graph.Requests, r => r.Url.Contains("evil", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_account_status_nobody_is_guessed_active()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """{"value":[{"id":"a","displayName":"Ann"}]}"""));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Client().GetUsersAsync(Ct));
    }

    [Fact]
    public async Task Waits_as_long_as_Graph_asks_when_throttled()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.TooManyRequests, "30"));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """{"value":[{"id":"a"}]}"""));

        var reading = Client().GetGroupMemberIdsAsync("g", Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(reading.IsCompleted);
        Assert.Equal(2, _graph.Requests.Count);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["a"], (await reading)!);
    }

    [Fact]
    public async Task A_missing_group_is_told_apart_from_an_empty_one()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.OK, """{"value":[]}"""));
        _graph.Responses.Enqueue((HttpStatusCode.NotFound, "{}"));
        var client = Client();

        Assert.Empty((await client.GetGroupMemberIdsAsync("g", Ct))!);
        Assert.Null(await client.GetGroupMemberIdsAsync("g", Ct));
    }

    [Fact]
    public async Task Other_failures_stop_the_run_without_retrying()
    {
        _graph.Responses.Enqueue((HttpStatusCode.OK, Token));
        _graph.Responses.Enqueue((HttpStatusCode.Forbidden, "{}"));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Client().GetUsersAsync(Ct));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal(2, _graph.Requests.Count);
    }

    /// <summary>Answers in order. A 429's body is its Retry-After in seconds.</summary>
    private sealed class FakeGraph : HttpMessageHandler, IHttpClientFactory
    {
        public Queue<(HttpStatusCode Status, string Body)> Responses { get; } = new();

        public List<(string Url, string? Authorization)> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
            var (status, body) = Responses.Dequeue();
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (status == HttpStatusCode.TooManyRequests)
            {
                response.Headers.Add("Retry-After", body);
            }

            return Task.FromResult(response);
        }
    }
}
