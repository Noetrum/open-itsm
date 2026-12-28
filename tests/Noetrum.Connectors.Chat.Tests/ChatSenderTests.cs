using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;

namespace Noetrum.Connectors.Chat.Tests;

public sealed class ChatSenderTests : IDisposable
{
    private static readonly ChatMessage Message = new("INC1 was created", "INC1", "Title", "P1", new Uri("https://itsm.example.com/work-items/1"));
    private readonly InstantTime _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeChat _chat = new();
    private readonly ChannelOptions _channel = new() { Name = "Desk", Kind = ChatKind.Slack, WebhookUrl = new Uri("https://hooks.example.com/secret-part") };

    public void Dispose() => _chat.Dispose();

    private Task<bool> SendAsync() => new ChatSender(_chat, _time, NullLogger<ChatSender>.Instance).SendAsync(_channel, Message, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Waits_as_long_as_it_is_told_to()
    {
        _chat.Answers.Enqueue(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)) } });
        Assert.True(await SendAsync());
        Assert.Equal(2, _chat.Received.Count);
        Assert.Contains(TimeSpan.FromSeconds(30), _time.Waits);
    }

    [Fact]
    public async Task Gives_up_for_now_when_the_service_stays_down()
    {
        _chat.Answer(HttpStatusCode.ServiceUnavailable, ChatSender.MaxAttempts);
        await Assert.ThrowsAsync<ChatUnavailableException>(SendAsync);
        Assert.Equal(ChatSender.MaxAttempts, _chat.Received.Count);
    }

    [Fact]
    public async Task Does_not_repeat_a_message_that_was_refused()
    {
        _chat.Answer(HttpStatusCode.BadRequest);
        Assert.False(await SendAsync());
        Assert.Single(_chat.Received);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task A_webhook_that_is_gone_keeps_its_messages_and_its_address_secret(HttpStatusCode status)
    {
        _chat.Answer(status);
        var error = await Assert.ThrowsAsync<ChatUnavailableException>(SendAsync);
        Assert.Single(_chat.Received);
        Assert.DoesNotContain("secret-part", error.ToString(), StringComparison.Ordinal);
    }
}
