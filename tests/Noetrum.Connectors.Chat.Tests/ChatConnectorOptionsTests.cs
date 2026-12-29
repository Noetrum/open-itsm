using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Chat.Tests;

public sealed class ChatConnectorOptionsTests
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Noetrum:Url"] = "https://itsm.example.com",
        ["Noetrum:ApiKey"] = "nk_x",
        ["Chat:Channels:0:Name"] = "Desk",
        ["Chat:Channels:0:Kind"] = "teams",
        ["Chat:Channels:0:WebhookUrl"] = "https://hooks.example.com/secret-part",
        ["Chat:Channels:1:Name"] = "Changes",
        ["Chat:Channels:1:Kind"] = "Slack",
        ["Chat:Channels:1:WebhookUrl"] = "https://hooks.example.com/other",
        ["Chat:Channels:1:Events:0"] = "ApprovalRequested",
        ["Chat:Channels:1:Types:0"] = "change",
    };

    [Fact]
    public async Task Every_service_can_be_built_and_channels_are_read()
    {
        await using var services = Build();
        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.NotNull(services.GetRequiredService<ChannelRelay>());
        Assert.Single(services.GetServices<IHostedService>());
        var channels = services.GetRequiredService<IOptions<ChatOptions>>().Value.Channels;
        Assert.Equal([ChatEvent.Created, ChatEvent.Assigned, ChatEvent.StatusChanged], channels[0].Wanted);
        Assert.Equal([ChatEvent.ApprovalRequested], channels[1].Wanted);
        Assert.Equal(["change"], channels[1].Types);
    }

    [Theory]
    [InlineData("Noetrum:Url", "http://api:8080")]
    [InlineData("Chat:PollInterval", "00:00:01")]
    [InlineData("Chat:MaxAge", "30.00:00:00")]
    [InlineData("Chat:StatePath", " ")]
    [InlineData("Chat:WebUrl", "itsm.example.com")]
    [InlineData("Chat:Channels:0:Name", "")]
    [InlineData("Chat:Channels:0:Name", "changes")]
    [InlineData("Chat:Channels:0:Kind", null)]
    [InlineData("Chat:Channels:0:Kind", "7")]
    [InlineData("Chat:Channels:0:WebhookUrl", "http://hooks.example.com/x")]
    [InlineData("Chat:Channels:0:Priority", "6")]
    [InlineData("Chat:Channels:1:Events:0", "9")]
    public async Task Wrong_settings_stop_it_from_starting(string key, string? value)
    {
        _settings[key] = value;
        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public async Task It_needs_a_channel()
    {
        foreach (var key in _settings.Keys.Where(k => k.StartsWith("Chat:", StringComparison.Ordinal)).ToList())
        {
            _settings.Remove(key);
        }

        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    /// <summary>The HTTP client factory logs every address by default, and here the address is the secret.</summary>
    [Fact]
    public async Task Webhook_addresses_are_never_logged()
    {
        using var log = new RecordingLogger();
        using var chat = new FakeChat();
        chat.Answer(HttpStatusCode.NotFound);
        var collection = Services(log);
        collection.AddHttpClient(ChatSender.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => chat);
        await using var services = collection.BuildServiceProvider();
        var channel = services.GetRequiredService<IOptions<ChatOptions>>().Value.Channels[0];
        var message = new ChatMessage("INC1 was created", "INC1", null, "P1", new Uri("https://itsm.example.com/work-items/1"));

        await Assert.ThrowsAsync<ChatUnavailableException>(() => services.GetRequiredService<ChatSender>().SendAsync(channel, message, TestContext.Current.CancellationToken));
        Assert.True(await services.GetRequiredService<ChatSender>().SendAsync(channel, message, TestContext.Current.CancellationToken));
        Assert.Contains(log.Lines, l => l.Contains("Posted INC1 to Desk", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, l => l.Contains("secret-part", StringComparison.Ordinal));
    }

    private ServiceCollection Services(ILoggerProvider? log = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Trace);
            if (log is not null)
            {
                b.AddProvider(log);
            }
        });
        services.AddSingleton<TimeProvider>(new InstantTime(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(_settings).Build());
        services.AddChatConnector();
        return services;
    }

    private ServiceProvider Build() => Services().BuildServiceProvider();

    private sealed class RecordingLogger : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            Lines.Add($"{state}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
