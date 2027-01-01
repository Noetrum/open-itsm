using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ChatStatus>))]
public enum ChatStatus
{
    /// <summary>For someone of the team to answer.</summary>
    Waiting = 0,

    Active = 1,

    Ended = 2,
}

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ChatEndReason>))]
public enum ChatEndReason
{
    /// <summary>One of the two ended it.</summary>
    Finished = 0,

    /// <summary>Nobody answered in time.</summary>
    Unanswered = 1,

    /// <summary>The requester's page was closed or lost its connection.</summary>
    RequesterLeft = 2,

    TicketClosed = 3,
}

/// <summary>
/// A live conversation between a ticket's requester and one of its team. Its messages are public notes on the ticket
/// (see <see cref="Note.ChatId"/>), so nothing has to be copied when it ends.
/// </summary>
/// <remarks>
/// Changed only while its row is locked. It has no row version, because what each side has seen is written without
/// that lock, every few seconds.
/// </remarks>
[Audited("servicedesk.chat")]
public sealed class Chat(Guid id, Guid workItemId, Guid requesterId, DateTimeOffset startedAt)
{
    public const int MessageMaxLength = 4000;
    public const int MaxMessages = 500;

    /// <summary>Someone whose page hasn't been heard of for this long has left. Browsers slow hidden pages down to about a call a minute.</summary>
    public static readonly TimeSpan LeftAfter = TimeSpan.FromMinutes(3);

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid RequesterId { get; private init; } = requesterId;

    /// <summary>Who answers it; null while it waits.</summary>
    public Guid? AgentId { get; private set; }

    public ChatStatus Status { get; private set; }

    public ChatEndReason? EndReason { get; private set; }

    public DateTimeOffset StartedAt { get; private init; } = startedAt;

    /// <summary>Since when it waits; starts again when the agent leaves.</summary>
    [AuditIgnore]
    public DateTimeOffset WaitingSince { get; private set; } = startedAt;

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>The number of its last message.</summary>
    [AuditIgnore]
    public int LastSequence { get; private set; }

    [AuditIgnore]
    public int RequesterSeenSequence { get; private set; }

    [AuditIgnore]
    public DateTimeOffset RequesterSeenAt { get; private set; } = startedAt;

    [AuditIgnore]
    public int AgentSeenSequence { get; private set; }

    [AuditIgnore]
    public DateTimeOffset? AgentSeenAt { get; private set; }

    public int NextSequence() => ++LastSequence;

    public void Accept(Guid agentId, DateTimeOffset now) => (AgentId, Status, AgentSeenAt) = (agentId, ChatStatus.Active, now);

    /// <summary>The agent left: someone else can answer.</summary>
    public void WaitAgain(DateTimeOffset now) => (AgentId, Status, AgentSeenAt, WaitingSince) = (null, ChatStatus.Waiting, null, now);

    public void End(ChatEndReason reason, DateTimeOffset now) => (Status, EndReason, EndedAt) = (ChatStatus.Ended, reason, now);
}

/// <summary>A team whose tickets' requesters can chat with it.</summary>
[Audited("servicedesk.chat_team")]
public sealed class ChatTeam(Guid groupId)
{
    public Guid GroupId { get; private init; } = groupId;
}

/// <summary>Someone who answers chats for now. Their page keeps moving the end, so closing it is enough to stop.</summary>
public sealed class ChatAvailability(Guid personId, DateTimeOffset until)
{
    public Guid PersonId { get; private init; } = personId;

    public DateTimeOffset Until { get; private set; } = until;
}
