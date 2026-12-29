using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Api.Conventions.Idempotency;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Idempotency-Key on POST against real Postgres: stored responses, per-caller scope, conflicts and expiry.</summary>
public sealed class IdempotencyTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Url = "/api/v1/work-items";

    private static readonly string[] WorkItemCreated = ["workitem.created"];

    private readonly PostgresFixture _postgres;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public IdempotencyTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<HttpResponseMessage> PostAsync(string subject, string? key, string body)
    {
        var request = TestRequests.Get(Url, subject);
        request.Method = HttpMethod.Post;
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(IdempotencyHeaders.Key, key);
        }

        return _http!.SendAsync(request, Ct);
    }

    private static string Incident(string title) => $$"""{"typeKey":"incident","title":"{{title}}"}""";

    private static async Task<Guid> IdAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();

    private async Task<int> CountTitledAsync(string subject, string title)
    {
        var filter = Uri.EscapeDataString($$"""{"==":[{"var":"title"},"{{title}}"]}""");
        var page = await new ApiClient(_http!, subject).GetJsonAsync<JsonObject>($"{Url}?filter={filter}");
        return page["items"]!.AsArray().Count;
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    [Fact]
    public async Task Repeated_key_replays_the_original_response_without_creating_twice()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();

        var first = await PostAsync("alice", key, Incident("idem-replay"));
        var second = await PostAsync("alice", key, Incident("idem-replay"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.False(first.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.Equal("true", Assert.Single(second.Headers.GetValues(IdempotencyHeaders.Replayed)));
        Assert.Equal(await IdAsync(first), await IdAsync(second));
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.Equal(first.Headers.ETag, second.Headers.ETag);
        Assert.Equal("application/json", second.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, await CountTitledAsync("alice", "idem-replay"));
    }

    [Fact]
    public async Task Requests_without_a_key_are_not_deduplicated()
    {
        _postgres.SkipIfUnavailable();

        await PostAsync("alice", null, Incident("idem-nokey"));
        await PostAsync("alice", null, Incident("idem-nokey"));

        Assert.Equal(2, await CountTitledAsync("alice", "idem-nokey"));
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_rejected()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();
        await PostAsync("alice", key, Incident("idem-a"));

        var reused = await PostAsync("alice", key, Incident("idem-b"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.Equal("application/problem+json", reused.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, await CountTitledAsync("alice", "idem-b"));
    }

    [Fact]
    public async Task Keys_are_scoped_to_the_caller()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();

        var alice = await PostAsync("alice", key, Incident("idem-scope"));
        var bob = await PostAsync("bob", key, Incident("idem-scope"));

        Assert.Equal(HttpStatusCode.Created, bob.StatusCode);
        Assert.False(bob.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.NotEqual(await IdAsync(alice), await IdAsync(bob));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("tab\tkey")]
    [InlineData("ünicode")]
    public async Task Malformed_keys_are_rejected(string key)
    {
        _postgres.SkipIfUnavailable();

        var response = await PostAsync("alice", key, Incident("idem-bad-key"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountTitledAsync("alice", "idem-bad-key"));
    }

    [Fact]
    public async Task Overlong_key_is_rejected()
    {
        _postgres.SkipIfUnavailable();

        var response = await PostAsync("alice", new string('k', IdempotencyRecord.KeyMaxLength + 1), Incident("idem-long-key"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Client_errors_are_stored_and_replayed()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();
        const string invalid = """{"typeKey":"incident","title":""}""";

        var first = await PostAsync("alice", key, invalid);
        var second = await PostAsync("alice", key, invalid);

        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.True(second.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await second.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Request_still_in_progress_returns_conflict_until_it_is_abandoned()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();
        var body = Incident("idem-in-progress");
        await SeedInProgressAsync("alice", key, body);

        var whileRunning = await PostAsync("alice", key, body);
        Assert.Equal(HttpStatusCode.Conflict, whileRunning.StatusCode);
        Assert.Equal(0, await CountTitledAsync("alice", "idem-in-progress"));

        // The original never finished (e.g. the process stopped); after the timeout the key can be used again.
        _time.Advance(TimeSpan.FromMinutes(6));
        var afterTimeout = await PostAsync("alice", key, body);
        Assert.Equal(HttpStatusCode.Created, afterTimeout.StatusCode);
        Assert.Equal(1, await CountTitledAsync("alice", "idem-in-progress"));

        var replay = await PostAsync("alice", key, body);
        Assert.True(replay.Headers.Contains(IdempotencyHeaders.Replayed));
    }

    [Fact]
    public async Task Expired_keys_run_again_and_are_cleaned_up()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();
        var first = await PostAsync("alice", key, Incident("idem-expiry"));

        _time.Advance(TimeSpan.FromHours(25));
        var second = await PostAsync("alice", key, Incident("idem-expiry"));

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.False(second.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.NotEqual(await IdAsync(first), await IdAsync(second));

        _time.Advance(TimeSpan.FromHours(25));
        var cleanup = _factory!.Services.GetRequiredService<IdempotencyCleanup>();
        // The hourly background cleanup also fires when the fake clock advances, so only the end state is asserted.
        await cleanup.DeleteExpiredAsync(Ct);
        Assert.False(await KeyExistsAsync("alice", key));
    }

    [Fact]
    public async Task New_api_keys_are_never_stored_and_a_repeat_issues_no_second_key()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(root, clientId);
        var url = $"/api/v1/integrations/clients/{clientId}/api-keys";
        var body = new { name = "Sync", expiresAt = _time.GetUtcNow().AddDays(30) };
        var key = NewKey();

        var first = await root.PostAsync(url, body, key);
        var second = await root.PostAsync(url, body, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.StartsWith("nk_", (await first.Content.ReadFromJsonAsync<JsonObject>(Ct))!["key"]!.GetValue<string>(), StringComparison.Ordinal);
        await AssertRepeatRefusedAsync(second, key);
        Assert.Single(await root.GetJsonAsync<JsonArray>(url));
    }

    [Fact]
    public async Task Webhook_secrets_are_never_stored_on_creation_or_rotation()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(root, clientId);
        const string url = "/api/v1/integrations/webhooks";
        var body = new { clientId, name = "Receiver", url = "https://hooks.example.com/x", eventTypes = WorkItemCreated };
        var createKey = NewKey();

        var created = await root.PostAsync(url, body, createKey);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await AssertRepeatRefusedAsync(await root.PostAsync(url, body, createKey), createKey);

        var rotateKey = NewKey();
        Task<HttpResponseMessage> RotateAsync() => root.SendHeadersAsync(
            HttpMethod.Post, $"{created.Headers.Location}/rotate-secret", null,
            ("If-Match", created.Headers.ETag!.ToString()), (IdempotencyHeaders.Key, rotateKey));
        Assert.Equal(HttpStatusCode.OK, (await RotateAsync()).StatusCode);
        await AssertRepeatRefusedAsync(await RotateAsync(), rotateKey);
    }

    [Fact]
    public async Task Errors_from_endpoints_that_return_secrets_are_still_replayed()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var url = $"/api/v1/integrations/clients/missing-{Guid.NewGuid():N}/api-keys";
        var body = new { name = "Sync", expiresAt = _time.GetUtcNow().AddDays(30) };
        var key = NewKey();

        var first = await root.PostAsync(url, body, key);
        var second = await root.PostAsync(url, body, key);

        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.True(second.Headers.Contains(IdempotencyHeaders.Replayed));
    }

    [Fact]
    public async Task Unauthorized_requests_never_reserve_a_key()
    {
        _postgres.SkipIfUnavailable();
        var key = NewKey();
        var request = TestRequests.Get("/api/v1/roles", "alice");
        request.Method = HttpMethod.Post;
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        request.Headers.TryAddWithoutValidation(IdempotencyHeaders.Key, key);

        var response = await _http!.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await KeyExistsAsync("alice", key));
    }

    private async Task AssertRepeatRefusedAsync(HttpResponseMessage repeat, string key)
    {
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Contains("shown only once", await repeat.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>();
        var record = await db.Records.AsNoTracking().SingleAsync(r => r.Scope == IntegrationFactory.RootSubject && r.Key == key, Ct);
        Assert.NotNull(record.StatusCode);
        Assert.Empty(record.Body!);
    }

    private async Task SeedInProgressAsync(string subject, string key, string body)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>();
        var now = _time.GetUtcNow();
        var hash = IdempotencyMiddleware.ComputeHash("POST", Url, Encoding.UTF8.GetBytes(body));
        db.Records.Add(new IdempotencyRecord(Guid.CreateVersion7(now), subject, key, hash, now, now.AddHours(24)));
        await db.SaveChangesAsync(Ct);
    }

    private async Task<bool> KeyExistsAsync(string subject, string key)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>();
        return await db.Records.AnyAsync(r => r.Scope == subject && r.Key == key, Ct);
    }
}
