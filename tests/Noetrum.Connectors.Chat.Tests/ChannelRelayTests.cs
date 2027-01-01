using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Chat.Tests;

public sealed class ChannelRelayTests : IDisposable
{
    private static readonly string[] Rerouted = ["assignmentGroupId", "priority"];
    private static readonly string[] Reprioritized = ["priority"];

    private readonly InstantTime _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeChat _chat = new();
    private readonly FakeNoetrum _noetrum = new();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"chat-{Guid.NewGuid():N}");
    private readonly ChannelOptions _channel = new() { Name = "Desk", Kind = ChatKind.Slack, WebhookUrl = new Uri("https://hooks.example.com/x") };

    public void Dispose()
    {
        _chat.Dispose();
        _noetrum.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private IEnumerable<string> Posted => _chat.Received.Select(r => (string)r.Body["text"]!);

    /// <summary>One run in a new process: only the state file carries over.</summary>
    private async Task<int> RunAsync()
    {
        var options = Options.Create(new ChatOptions { StatePath = Path.Combine(_directory, "nested", "channels.json") });
        using var states = new ChannelStateStore(options);
        using var http = new HttpClient(_noetrum, disposeHandler: false);
        var url = new Uri("https://itsm.example.com");
        var relay = new ChannelRelay(
            NoetrumClientFactory.Create(new NoetrumClientOptions { BaseUrl = url, Token = _ => ValueTask.FromResult("nk_x") }, http),
            new ChatSender(_chat, _time, NullLogger<ChatSender>.Instance), states, options,
            Options.Create(new NoetrumOptions { Url = url, ApiKey = "nk_x" }), _time, NullLogger<ChannelRelay>.Instance);
        return await relay.RunAsync(_channel, TestContext.Current.CancellationToken);
    }

    private void Raise(string type, string title, object? data = null, string? group = "network", int priority = 3, string typeKey = "incident") =>
        _noetrum.Raise(type, _time.Now, title, data, group, priority, typeKey);

    [Fact]
    public async Task A_new_channel_starts_now_and_hears_about_each_event_once()
    {
        Raise("workitem.created", "Old news");
        _time.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(0, await RunAsync());

        Raise("workitem.created", "First");
        Raise("workitem.state_changed", "Second");
        Assert.Equal(2, await RunAsync());
        Assert.Equal(0, await RunAsync());
        Assert.Equal(["INC2 was created: First", "INC3 is now New: Second"], Posted);
    }

    [Fact]
    public async Task A_failure_halfway_repeats_nothing_and_loses_nothing()
    {
        await RunAsync();
        Raise("workitem.created", "First");
        Raise("workitem.created", "Second");
        _chat.Answer(HttpStatusCode.OK);
        _chat.Answer(HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<ChatUnavailableException>(RunAsync);

        _chat.Received.Clear();
        Assert.Equal(1, await RunAsync());
        Assert.EndsWith("Second", Assert.Single(Posted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task News_that_waited_too_long_is_left_out()
    {
        await RunAsync();
        Raise("workitem.created", "Before the outage");
        _time.Now += TimeSpan.FromHours(2);
        Raise("workitem.created", "After it");
        Assert.Equal(1, await RunAsync());
        Assert.EndsWith("After it", Assert.Single(Posted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_channel_only_hears_what_it_asked_for()
    {
        await RunAsync();
        _channel.Groups.Add("Network");
        _channel.Types.Add("incident");
        _channel.Priority = 2;
        Raise("workitem.created", "Wanted", priority: 2);
        Raise("workitem.created", "Derived type", priority: 1, typeKey: "security_incident");
        Raise("workitem.created", "Other group", group: "desk", priority: 1);
        Raise("workitem.created", "No group", group: null, priority: 1);
        Raise("workitem.created", "Not urgent", priority: 3);
        Raise("workitem.note_added", "Not an event it wants", priority: 1);
        Raise("workitem.updated", "Routed", new { changedFields = Rerouted }, priority: 1);
        Raise("workitem.updated", "Other change", new { changedFields = Reprioritized }, priority: 1);
        _noetrum.Raise("workitem.created", _time.Now, null, null, null, 1, "incident");
        Assert.Equal(3, await RunAsync());
        Assert.Equal(["Wanted", "Derived type", "Routed"], Posted.Select(t => t.Split(": ")[1]));
        Assert.DoesNotContain("workitem.note_added", _noetrum.TypesAsked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Messages_of_a_live_chat_are_left_out()
    {
        _channel.Events.Add(ChatEvent.NoteAdded);
        await RunAsync();
        Raise("workitem.note_added", "In a chat", new { chatId = Guid.NewGuid() });
        Raise("workitem.note_added", "A reply", new { chatId = (Guid?)null });
        Assert.Equal(1, await RunAsync());
        Assert.EndsWith("A reply", Assert.Single(Posted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Long_backlogs_are_read_page_by_page()
    {
        await RunAsync();
        for (var i = 0; i < 450; i++)
        {
            Raise("workitem.created", $"Item {i}", priority: i % 100 == 0 ? 1 : 4);
        }

        _channel.Priority = 1;
        Assert.Equal(5, await RunAsync());
        Assert.Equal(["Item 0", "Item 100", "Item 200", "Item 300", "Item 400"], Posted.Select(t => t.Split(": ")[1]));
    }

    /// <summary>The event feed and the work items, as the API returns them.</summary>
    private sealed class FakeNoetrum : HttpMessageHandler
    {
        private readonly List<JsonObject> _events = [];
        private readonly Dictionary<string, JsonObject> _items = [];

        public string TypesAsked { get; private set; } = string.Empty;

        /// <summary>An event about a new item; one without a title can't be read.</summary>
        public void Raise(string type, DateTimeOffset at, string? title, object? data, string? group, int priority, string typeKey)
        {
            var id = Guid.NewGuid().ToString();
            var content = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(data ?? new { }))!.AsObject();
            content["id"] = id;
            _events.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["type"] = type, ["time"] = at.ToString("O"), ["data"] = content });
            if (title is not null)
            {
                _items[id] = new JsonObject
                {
                    ["id"] = id,
                    ["number"] = $"INC{_events.Count}",
                    ["title"] = title,
                    ["typeKey"] = typeKey,
                    ["coreTypeKey"] = "incident",
                    ["statusLabel"] = "New",
                    ["priority"] = priority,
                    ["assignmentGroup"] = group is null ? null : new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["key"] = group, ["name"] = group },
                };
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path != "/api/v1/events")
            {
                return Task.FromResult(_items.TryGetValue(path.Split('/')[^1], out var item)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(item) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = JsonContent.Create(new { status = 404 }, new MediaTypeHeaderValue("application/problem+json")) });
            }

            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            TypesAsked = query["types"]!;
            var (after, limit) = (int.Parse(query["after"]!, null), int.Parse(query["limit"]!, null));
            var matching = _events.Select((e, i) => (Event: e, Sequence: i + 1)).Where(e => e.Sequence > after && TypesAsked.Split(',').Contains((string)e.Event["type"]!)).ToList();
            var page = matching.Take(limit).ToList();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    events = page.Select(e => e.Event),
                    cursor = page.Count > 0 ? page[^1].Sequence : after,
                    hasMore = matching.Count > limit,
                }),
            });
        }
    }
}
