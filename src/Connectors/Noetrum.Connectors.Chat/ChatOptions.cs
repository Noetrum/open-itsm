namespace Noetrum.Connectors.Chat;

internal enum ChatKind
{
    Teams,
    Slack,
}

/// <summary>What a channel can be told about.</summary>
internal enum ChatEvent
{
    Created,

    /// <summary>Routed to a group after it was created.</summary>
    Assigned,
    StatusChanged,
    NoteAdded,
    ApprovalRequested,
    ApprovalCompleted,
}

internal sealed class ChatOptions
{
    public const string SectionName = "Chat";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Events older than this are left out, so an outage isn't followed by a flood of old news.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Where the connector keeps how far each channel has got. Put it on a volume.</summary>
    public string StatePath { get; set; } = "state/channels.json";

    /// <summary>The address people open Noetrum at, for links; <c>Noetrum:Url</c> when not set.</summary>
    public Uri? WebUrl { get; set; }

    public IList<ChannelOptions> Channels { get; } = [];

    internal string? FindError()
    {
        if (PollInterval < TimeSpan.FromSeconds(5) || PollInterval > TimeSpan.FromMinutes(10))
        {
            return "Chat:PollInterval must be between 5 seconds and 10 minutes.";
        }

        if (MaxAge < TimeSpan.FromMinutes(1) || MaxAge > TimeSpan.FromDays(7))
        {
            return "Chat:MaxAge must be between 1 minute and 7 days.";
        }

        if (string.IsNullOrWhiteSpace(StatePath))
        {
            return "Chat:StatePath can't be empty.";
        }

        if (WebUrl is { } web && !(web.IsAbsoluteUri && (web.Scheme == Uri.UriSchemeHttps || web.Scheme == Uri.UriSchemeHttp)))
        {
            return "Chat:WebUrl must be a web address.";
        }

        if (Channels.Count == 0)
        {
            return "Add at least one channel, starting with Chat:Channels:0:Name.";
        }

        if (Channels.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            return "Each channel under Chat:Channels needs its own Name.";
        }

        return Channels.Select(c => c.FindError()).FirstOrDefault(e => e is not null);
    }
}

/// <summary>One Teams or Slack channel and what it's told about. Empty lists mean no limit.</summary>
internal sealed class ChannelOptions
{
    private static readonly ChatEvent[] DefaultEvents = [ChatEvent.Created, ChatEvent.Assigned, ChatEvent.StatusChanged];

    /// <summary>For logs, and to remember how far the channel has got.</summary>
    public string Name { get; set; } = string.Empty;

    public ChatKind? Kind { get; set; }

    /// <summary>A secret: whoever has it can post to the channel. Never logged.</summary>
    public Uri? WebhookUrl { get; set; }

    public IList<ChatEvent> Events { get; } = [];

    /// <summary>Keys of assignment groups.</summary>
    public IList<string> Groups { get; } = [];

    /// <summary>Type keys. A built-in type includes the types derived from it.</summary>
    public IList<string> Types { get; } = [];

    /// <summary>The least urgent priority to include: 2 means P1 and P2.</summary>
    public int? Priority { get; set; }

    /// <summary>Whether messages show titles, which everyone in the channel can then read.</summary>
    public bool ShowTitle { get; set; } = true;

    internal IReadOnlyCollection<ChatEvent> Wanted => Events.Count > 0 ? [.. Events] : DefaultEvents;

    internal string? FindError()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "Every channel under Chat:Channels needs a Name.";
        }

        if (Kind is not { } kind || !Enum.IsDefined(kind))
        {
            return $"Channel '{Name}' needs a Kind: Teams or Slack.";
        }

        if (WebhookUrl is not { IsAbsoluteUri: true } url || url.Scheme != Uri.UriSchemeHttps)
        {
            return $"Channel '{Name}' needs an https WebhookUrl.";
        }

        if (Events.Any(e => !Enum.IsDefined(e)))
        {
            return $"Channel '{Name}' lists an unknown event. Events are {string.Join(", ", Enum.GetNames<ChatEvent>())}.";
        }

        return Priority is < 1 or > 5 ? $"Channel '{Name}': Priority must be from 1 to 5." : null;
    }
}
