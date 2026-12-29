using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Client;
using Noetrum.Connectors.Chat;
using Noetrum.Connectors.Core;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>The Teams and Slack connector against the real API and event feed, with a stand-in for the chat service.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class ChatConnectorTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    // On a whole second: the database keeps microseconds, so an event would otherwise seem older than the moment it happened.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"chat-{Guid.NewGuid():N}");

    public ChatConnectorTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task PublishAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Ct) > 0)
        {
        }

        // Past the feed's settling time.
        _time.Advance(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_channel_hears_about_tickets_with_no_more_than_two_read_permissions()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"chat-{Guid.NewGuid():N}"[..20];
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "events.read", "workitems.read");
        await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" }));
        var key = (await ReadAsync<CreatedKey>(await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Chat", expiresAt = _time.GetUtcNow().AddDays(1) }))).Key;

        var clientOptions = new NoetrumClientOptions { BaseUrl = _factory!.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var api = _factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(clientOptions)]);
        using var chat = new FakeChat();
        var options = Options.Create(new ChatOptions { StatePath = Path.Combine(_directory, "channels.json"), WebUrl = new Uri("https://itsm.example.com") });
        using var states = new ChannelStateStore(options);
        var relay = new ChannelRelay(
            NoetrumClientFactory.Create(clientOptions, api), new ChatSender(chat, TimeProvider.System, NullLogger<ChatSender>.Instance), states, options,
            Options.Create(new NoetrumOptions()), _time, NullLogger<ChannelRelay>.Instance);
        var channel = new ChannelOptions { Name = "Urgent", Kind = ChatKind.Teams, WebhookUrl = new Uri("https://hooks.example.com/x"), Priority = 1 };
        foreach (var kind in Enum.GetValues<ChatEvent>())
        {
            channel.Events.Add(kind);
        }

        await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Before the channel", priority = 1 }));
        await PublishAsync();
        Assert.Equal(0, await relay.RunAsync(channel, Ct));

        await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Slow mouse", priority = 4 }));
        var urgent = await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Mail is down", description = "Body stays private", priority = 1 }));
        await ReadAsync<JsonObject>(await DeskManager.PostAsync($"{WorkItems}/{urgent.Id}/notes", new { body = "Note stays private", visibility = "Internal" }));
        await PublishAsync();
        Assert.Equal(2, await relay.RunAsync(channel, Ct));

        var read = await DeskManager.GetAsync($"{WorkItems}/{urgent.Id}");
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{urgent.Id}", """{"status":"in_progress"}""", read.Headers.ETag!.ToString())).StatusCode);
        await PublishAsync();
        Assert.Equal(1, await relay.RunAsync(channel, Ct));
        Assert.Equal(0, await relay.RunAsync(channel, Ct));

        string Headline(JsonObject body) => (string)body["attachments"]![0]!["content"]!["body"]![0]!["inlines"]![0]!["text"]!;
        Assert.Equal([$"{urgent.Number} was created", $"{urgent.Number} has a new note", $"{urgent.Number} is now In progress"], chat.Received.Select(Headline));
        Assert.All(chat.Received, body =>
        {
            var text = body.ToJsonString();
            Assert.Contains("Mail is down", text, StringComparison.Ordinal);
            Assert.Contains($"https://itsm.example.com/work-items/{urgent.Id}", text, StringComparison.Ordinal);
            Assert.DoesNotContain("private", text, StringComparison.Ordinal);
        });
    }

    private sealed class FakeChat : HttpMessageHandler, IHttpClientFactory
    {
        public List<JsonObject> Received { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Received.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject());
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }
}
