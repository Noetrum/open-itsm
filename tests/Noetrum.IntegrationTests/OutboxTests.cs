using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Transactional outbox against real Postgres: events commit with changes and are dispatched at least once.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class OutboxTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly RecordingHandler _handler = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public OutboxTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Outbox:MaxAttempts", "2")
            .WithServices(services => services.AddSingleton<IOutboxHandler>(_handler).AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private OutboxDispatcher Dispatcher => _factory!.Services.GetRequiredService<OutboxDispatcher>();

    private async Task<Guid> CreateIncidentAsync(string title)
    {
        var response = await new ApiClient(_http!, "alice").PostAsync("/api/v1/work-items", new { typeKey = "incident", title });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
    }

    private async Task<OutboxMessage> MessageForAsync(Guid workItem)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var messages = await db.OutboxMessages.AsNoTracking().Where(m => m.Type == "workitem.created").ToListAsync(Ct);
        return messages.Single(m => JsonNode.Parse(m.Payload)!["id"]!.GetValue<Guid>() == workItem);
    }

    // Bounded so a dispatcher that never marks messages processed fails the test instead of hanging it.
    private async Task DrainAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            if (await Dispatcher.DispatchBatchAsync(Ct) == 0)
            {
                return;
            }
        }

        Assert.Fail("The outbox never drained.");
    }

    [Fact]
    public async Task Created_work_item_event_is_dispatched_once()
    {
        _postgres.SkipIfUnavailable();
        var id = await CreateIncidentAsync("Printer jam");

        await DrainAsync();
        await DrainAsync();

        Assert.Single(_handler.Received, m => m.Type == "workitem.created" && m.Payload.Contains(id.ToString(), StringComparison.Ordinal));
        Assert.True((await MessageForAsync(id)).IsProcessed);
    }

    [Fact]
    public async Task Failing_handler_is_retried_with_backoff_then_left_dead()
    {
        _postgres.SkipIfUnavailable();
        var id = await CreateIncidentAsync("fail-me");
        _handler.FailFor = id;

        await DrainAsync();
        var afterFirst = await MessageForAsync(id);
        Assert.False(afterFirst.IsProcessed);
        Assert.Equal(1, afterFirst.Attempts);
        Assert.Contains("InvalidOperationException", afterFirst.LastError, StringComparison.Ordinal);

        await DrainAsync();
        Assert.Equal(1, (await MessageForAsync(id)).Attempts);

        _time.Advance(TimeSpan.FromHours(2));
        await DrainAsync();
        Assert.Equal(2, (await MessageForAsync(id)).Attempts);

        // MaxAttempts is 2 here: the message is now dead and isn't picked up again, even after the handler recovers.
        _handler.FailFor = null;
        _time.Advance(TimeSpan.FromHours(2));
        await DrainAsync();
        var dead = await MessageForAsync(id);
        Assert.Equal(2, dead.Attempts);
        Assert.False(dead.IsProcessed);
    }

    private sealed class RecordingHandler : IOutboxHandler
    {
        private readonly List<OutboxMessage> _received = [];

        public Guid? FailFor { get; set; }

        public IReadOnlyList<OutboxMessage> Received
        {
            get
            {
                lock (_received)
                {
                    return [.. _received];
                }
            }
        }

        public bool CanHandle(string eventType) => eventType.StartsWith("workitem.", StringComparison.Ordinal);

        public Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
        {
            if (FailFor is { } id && message.Payload.Contains(id.ToString(), StringComparison.Ordinal))
            {
                throw new InvalidOperationException("handler failed");
            }

            lock (_received)
            {
                _received.Add(message);
            }

            return Task.CompletedTask;
        }
    }
}
