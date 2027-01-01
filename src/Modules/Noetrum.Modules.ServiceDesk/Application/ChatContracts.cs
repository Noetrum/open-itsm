using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="AgentName">Who answers it; null while it waits.</param>
/// <param name="IsRequester">You're the requester in it.</param>
/// <param name="IsAgent">You're the one answering it.</param>
public sealed record ChatDto(Guid Id, ChatStatus Status, ChatEndReason? EndReason, string? AgentName, bool IsRequester, bool IsAgent, DateTimeOffset StartedAt, DateTimeOffset? EndedAt);

/// <param name="Sequence">Its place in the chat, from 1. Pass the last one you have as <c>after</c>.</param>
public sealed record ChatMessageDto(int Sequence, string Body, string AuthorName, bool IsMine, DateTimeOffset SentAt);

/// <param name="Chat">The ticket's latest chat, open or ended; null when it never had one.</param>
/// <param name="CanStart">You can start one now: you're the requester, and someone is available.</param>
/// <param name="CanAnswer">You can accept the one that's waiting.</param>
/// <param name="Messages">Those of <see cref="Chat"/> after <c>after</c>, oldest first.</param>
public sealed record WorkItemChatDto(ChatDto? Chat, bool CanStart, bool CanAnswer, IReadOnlyList<ChatMessageDto> Messages);

/// <param name="Body">Plain text, at most 4,000 characters.</param>
public sealed record ChatMessageRequest(string? Body);

/// <param name="Sequence">The last message shown.</param>
public sealed record ChatSeenRequest(int Sequence);

/// <param name="HasUnseen">There are messages you haven't seen; always true while it waits.</param>
public sealed record MyChatDto(Guid WorkItemId, string Number, string Title, ChatStatus Status, string RequesterName, DateTimeOffset WaitingSince, bool HasUnseen);

/// <param name="IsEnabled">Chat is on in the system settings.</param>
/// <param name="AvailableUntil">When you stop being available unless it's renewed; null when you aren't.</param>
/// <param name="Items">Those you're answering, then those waiting that you can answer, the longest wait first.</param>
public sealed record MyChatsDto(bool IsEnabled, DateTimeOffset? AvailableUntil, IReadOnlyList<MyChatDto> Items);
