using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Noetrum.Client.Models;
using JsonObject = Noetrum.Client.Models.JsonObject;

namespace Noetrum.Client.Tests;

public sealed class NoetrumClientTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("0194f5a0-0000-7000-8000-000000000001");
    private readonly FakeServer _server = new();
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => _server.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private NoetrumClient Client(string baseUrl = "https://itsm.example/")
    {
        var options = new NoetrumClientOptions { BaseUrl = new Uri(baseUrl), Token = _ => ValueTask.FromResult("nk_abc_secret"), TimeProvider = _time };
        return NoetrumClientFactory.Create(options, KiotaClientFactory.Create(NoetrumClientFactory.CreateHandlers(options), _server));
    }

    [Fact]
    public async Task Sends_the_token_and_changes_only_what_was_read()
    {
        _server.Replies(HttpStatusCode.OK, """{"title":"Printer","priority":2}""", r => r.Headers.ETag = new EntityTagHeaderValue("\"42\""));
        _server.Replies(HttpStatusCode.OK, """{"title":"Printer"}""", r => r.Headers.ETag = new EntityTagHeaderValue("\"43\""));
        var tag = new EntityTag();
        var item = Client().Api.V1.WorkItems[Id];

        var read = await item.GetAsync(tag.Read, Ct);
        Assert.Equal(("Printer", 2, "\"42\""), (read!.Title, read.Priority, tag.Value));

        await item.PatchAsync(new JsonObject { ["status"] = "in_progress", ["assigneeId"] = null }, tag.IfMatch, Ct);

        Assert.Equal([$"https://itsm.example/api/v1/work-items/{Id}", $"https://itsm.example/api/v1/work-items/{Id}"], _server.Requests.Select(r => r.Url));
        Assert.All(_server.Requests, r => Assert.Equal("Bearer nk_abc_secret", r.Header("Authorization")));
        var patch = _server.Requests[1];
        Assert.Equal(("\"42\"", "application/merge-patch+json"), (patch.Header("If-Match"), patch.ContentType));
        Assert.Equal("""{"status":"in_progress","assigneeId":null}""", patch.Body);
        Assert.Equal("\"43\"", tag.Value);
    }

    [Fact]
    public async Task Changing_something_that_was_never_read_is_refused_before_sending() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Client().Api.V1.WorkItems[Id].PatchAsync(new JsonObject(), new EntityTag().IfMatch, Ct));

    [Fact]
    public async Task The_token_stays_with_its_server()
    {
        _server.Replies(HttpStatusCode.OK, "{}");
        await Client().Api.V1.WorkItems[Id].WithUrl("https://elsewhere.example/x").GetAsync(cancellationToken: Ct);
        Assert.Null(_server.Requests.Single().Header("Authorization"));
    }

    [Fact]
    public async Task A_rate_limited_post_is_sent_again_after_the_wait_asked_for()
    {
        _server.Replies(HttpStatusCode.TooManyRequests, null, r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(5)));
        _server.Replies(HttpStatusCode.Created, """{"title":"Down"}""");

        var sending = Client().Api.V1.WorkItems.PostAsync(new CreateWorkItemRequest { TypeKey = "incident", Title = "Down" }, r => r.IdempotencyKey("k1"), Ct);
        await _server.FirstReply.WaitAsync(Ct);
        while (!sending.IsCompleted)
        {
            Assert.InRange(_time.GetUtcNow() - _time.Start, TimeSpan.Zero, TimeSpan.FromMinutes(1));
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, Ct);
        }

        Assert.Equal("Down", (await sending)!.Title);
        Assert.Equal(2, _server.Requests.Count);
        Assert.Equal(_server.Requests[0].Body, _server.Requests[1].Body);
        Assert.Contains("\"title\":\"Down\"", _server.Requests[1].Body, StringComparison.Ordinal);
        Assert.Equal("k1", _server.Requests[1].Header("Idempotency-Key"));
        Assert.True(_time.GetUtcNow() - _time.Start >= TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Nothing_is_repeated_that_may_have_been_done_or_would_wait_too_long(HttpStatusCode status)
    {
        _server.Replies(status, null, r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2)));
        var thrown = await Assert.ThrowsAnyAsync<ApiException>(() => Client().Api.V1.WorkItems.PostAsync(new CreateWorkItemRequest(), cancellationToken: Ct));
        Assert.Equal((int)status, thrown.ResponseStatusCode);
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task Problems_are_thrown_with_what_went_wrong()
    {
        _server.Replies(HttpStatusCode.PreconditionFailed, """{"title":"Precondition Failed","status":412,"detail":"It changed since you read it."}""", problem: true);
        var changed = await Assert.ThrowsAsync<ProblemDetails>(() => Client().Api.V1.WorkItems[Id].GetAsync(cancellationToken: Ct));
        Assert.Equal((412, "It changed since you read it."), (changed.ResponseStatusCode, changed.Message));

        _server.Replies(HttpStatusCode.BadRequest, """{"title":"Invalid","errors":{"title":["Say what's wrong."]}}""", problem: true);
        var invalid = await Assert.ThrowsAsync<HttpValidationProblemDetails>(() => Client().Api.V1.WorkItems[Id].GetAsync(cancellationToken: Ct));
        Assert.Equal("Invalid", invalid.Message);
        Assert.Equal(["Say what's wrong."], invalid.FieldErrors["title"]);
    }

    [Fact]
    public async Task Free_form_json_is_read_and_sent_unchanged()
    {
        const string json = """{"text":"a","none":null,"yes":true,"whole":3,"part":1.25,"list":["x",2,{"deep":[null]}],"day":"2026-12-26","nested":{"a":{"b":1}}}""";
        _server.Replies(HttpStatusCode.OK, $$"""{"ext":{{json}}}""");
        _server.Replies(HttpStatusCode.OK, "{}");
        var item = Client().Api.V1.WorkItems[Id];

        var ext = (await item.GetAsync(cancellationToken: Ct))!.Ext!;
        Assert.Equal(json, ext.Values.ToJsonString());
        Assert.Equal("2026-12-26", ext["day"]!.GetValue<string>());

        await item.PatchAsync(new JsonObject(JsonNode.Parse(json)!.AsObject()), cancellationToken: Ct);
        Assert.Equal(json, _server.Requests[1].Body);
    }

    [Fact]
    public async Task Values_of_any_kind_are_kept()
    {
        _server.Replies(HttpStatusCode.OK, """{"catalogRequest":{"answers":[{"key":"a","value":true},{"key":"b","value":["x"]}]}}""");
        var item = await Client().Api.V1.WorkItems[Id].GetAsync(cancellationToken: Ct);
        var answers = item!.CatalogRequest!.Answers!;
        Assert.True(Assert.IsType<UntypedBoolean>(answers[0].Value).GetValue());
        Assert.Equal("""["x"]""", JsonObject.ToNode(answers[1].Value)!.ToJsonString());
    }

    [Theory]
    [InlineData("/relative")]
    [InlineData("ftp://itsm.example")]
    public void The_address_must_be_a_web_address(string url) =>
        Assert.Throws<ArgumentException>(() => NoetrumClientFactory.Create(new Uri(url, UriKind.RelativeOrAbsolute), "t"));

    private sealed record Sent(string Url, string? ContentType, string Body, Dictionary<string, string> Headers)
    {
        public string? Header(string name) => Headers.GetValueOrDefault(name);
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _replies = new();
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<Sent> Requests { get; } = [];

        public Task FirstReply => _first.Task;

        public void Replies(HttpStatusCode status, string? json, Action<HttpResponseMessage>? configure = null, bool problem = false)
        {
            var response = new HttpResponseMessage(status);
            if (json is not null)
            {
                response.Content = new StringContent(json, Encoding.UTF8, problem ? "application/problem+json" : "application/json");
            }

            configure?.Invoke(response);
            _replies.Enqueue(response);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Sent(request.RequestUri!.ToString(), request.Content?.Headers.ContentType?.MediaType, body,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase)));
            _first.TrySetResult();
            return _replies.Dequeue();
        }
    }
}
