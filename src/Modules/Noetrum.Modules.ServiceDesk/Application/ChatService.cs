using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Chats between a ticket's requester and its team. The requester starts one (<c>workitems.comment</c>), and someone with
/// <c>workitems.chat</c> on the ticket accepts it. Everyone who can read the ticket can read it, since its messages are
/// public notes. Access is checked again on every call, so losing it ends someone's part at once.
/// </summary>
public sealed partial class ChatService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    IContactDirectory contacts,
    IPersonPermissions permissions,
    ISystemSettings settings,
    TimeProvider timeProvider,
    ILogger<ChatService> logger)
{
    /// <summary>At most this many chats are listed, and this many available people are looked at.</summary>
    private const int ListLimit = 100;
    private const int MaxTeamMembers = 1000;
    private const string AgentLock = "servicedesk.chat-agent";

    private static readonly WorkItemError AlreadyOpen = WorkItemError.Conflict("You have an open chat already. End that one first.");
    private static readonly WorkItemError Over = WorkItemError.Conflict("This chat has ended.");

    public async Task<WorkItemResult<WorkItemChatDto>> GetAsync(Guid id, int after, CancellationToken cancellationToken)
    {
        if (after < 0)
        {
            return WorkItemError.Invalid("after", "Use the number of a message, or 0.");
        }

        var actor = await workItems.GetActorAsync(cancellationToken);
        return await ReadAsync(actor, id, cancellationToken) is { } item ? await ToDtoAsync(actor, item, after, cancellationToken) : WorkItemError.NotFound;
    }

    /// <summary>Starts a chat with its first message. Only for the requester, and only when someone can answer.</summary>
    public async Task<WorkItemResult<WorkItemChatDto>> StartAsync(Guid id, ChatMessageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (!MayStart(actor, item))
        {
            LogDenied(logger, "start", id);
            return WorkItemError.Forbidden("Only the requester can start a chat.");
        }

        if (Validate(request.Body, out var body) is { } invalid)
        {
            return invalid;
        }

        var me = actor.PersonId!.Value;
        if (await db.Chats.AnyAsync(c => c.EndedAt == null && (c.WorkItemId == id || c.RequesterId == me), cancellationToken))
        {
            return AlreadyOpen;
        }

        if (!await IsAvailableAsync(item, cancellationToken))
        {
            return WorkItemError.Conflict("Nobody can chat right now. Reply on the ticket instead.");
        }

        var now = timeProvider.GetUtcNow();
        var chat = new Chat(OrderedIds.Next(now), id, me, now);
        db.Chats.Add(chat);
        try
        {
            // One save, so there's never a chat without its first message.
            await AddMessageAsync(chat, item, me, body, now, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return AlreadyOpen;
        }

        LogStarted(logger, chat.Id, id);
        return await ToDtoAsync(actor, item, 0, cancellationToken);
    }

    /// <summary>Takes a waiting chat. The first to accept gets it, and the ticket too when it's their team's and nobody's yet.</summary>
    public async Task<WorkItemResult<WorkItemChatDto>> AcceptAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (!MayAnswer(actor, item))
        {
            LogDenied(logger, "accept", id);
            return WorkItemError.Forbidden("You can't answer chats on this ticket.");
        }

        var me = actor.PersonId!.Value;
        var max = await settings.GetAsync(ServiceDeskSettings.ChatsPerAgent, cancellationToken);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Before the chat's row, and always in that order, so two accepts can't wait for each other.
            await db.Database.AcquireTransactionLockAsync(AgentLock, me.ToString("N"), cancellationToken);
            if (await LockOpenAsync(id, cancellationToken) is not { } chat)
            {
                return Over;
            }

            if (chat.Status != ChatStatus.Waiting)
            {
                return chat.AgentId == me ? await ToDtoAsync(actor, item, 0, cancellationToken) : WorkItemError.Conflict("Someone else answered this chat.");
            }

            if (await db.Chats.CountAsync(c => c.AgentId == me && c.Status == ChatStatus.Active, cancellationToken) >= max)
            {
                return WorkItemError.Conflict($"You can answer at most {max} chats at a time. End one first.");
            }

            chat.Accept(me, timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            LogAccepted(logger, chat.Id, id, me);
        }

        await TakeTicketAsync(actor, id, cancellationToken);
        return await ToDtoAsync(actor, item, 0, cancellationToken);
    }

    public async Task<WorkItemResult<WorkItemChatDto>> SendAsync(Guid id, ChatMessageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (Validate(request.Body, out var body) is { } invalid)
        {
            return invalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockOpenAsync(id, cancellationToken) is not { } chat)
        {
            return Over;
        }

        if (!TakesPart(actor, item, chat))
        {
            LogDenied(logger, "send", id);
            return WorkItemError.Forbidden("You don't take part in this chat.");
        }

        if (chat.LastSequence >= Chat.MaxMessages)
        {
            return WorkItemError.Conflict($"A chat can have at most {Chat.MaxMessages} messages. Continue with replies on the ticket.");
        }

        var after = chat.LastSequence;
        await AddMessageAsync(chat, item, actor.PersonId!.Value, body, timeProvider.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await ToDtoAsync(actor, item, after, cancellationToken);
    }

    /// <summary>
    /// Says which messages are on someone's screen, and so that they're still there. Written without the chat's lock or the
    /// audit log: it happens every few seconds and says nothing about the ticket.
    /// </summary>
    public async Task<WorkItemError?> SeenAsync(Guid id, ChatSeenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (await db.Chats.AsNoTracking().SingleOrDefaultAsync(c => c.WorkItemId == id && c.EndedAt == null, cancellationToken) is not { } chat)
        {
            return Over;
        }

        if (!TakesPart(actor, item, chat))
        {
            return WorkItemError.Forbidden("You don't take part in this chat.");
        }

        if (request.Sequence < 0 || request.Sequence > chat.LastSequence)
        {
            return WorkItemError.Invalid("sequence", "There's no such message.");
        }

        var (now, seen, me) = (timeProvider.GetUtcNow(), request.Sequence, actor.PersonId);
        var open = db.Chats.Where(c => c.Id == chat.Id && c.EndedAt == null);
        if (chat.RequesterId == me)
        {
            await open.ExecuteUpdateAsync(
                set => set.SetProperty(c => c.RequesterSeenAt, now).SetProperty(c => c.RequesterSeenSequence, c => c.RequesterSeenSequence > seen ? c.RequesterSeenSequence : seen), cancellationToken);
        }
        else
        {
            await open.Where(c => c.AgentId == me).ExecuteUpdateAsync(
                set => set.SetProperty(c => c.AgentSeenAt, now).SetProperty(c => c.AgentSeenSequence, c => c.AgentSeenSequence > seen ? c.AgentSeenSequence : seen), cancellationToken);
        }

        return null;
    }

    public async Task<WorkItemError?> EndAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await LockOpenAsync(id, cancellationToken) is not { } chat)
        {
            return null;
        }

        if (!TakesPart(actor, item, chat))
        {
            LogDenied(logger, "end", id);
            return WorkItemError.Forbidden("You don't take part in this chat.");
        }

        await EndCoreAsync(chat, ChatEndReason.Finished, item.TypeKey, actor.PersonId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>The chats you're answering and those you could, for people with <c>workitems.chat</c>.</summary>
    public async Task<MyChatsDto> ListMineAsync(CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (actor.PersonId is not { } me || await settings.GetAsync(ServiceDeskSettings.ChatEnabled, cancellationToken) == 0)
        {
            return new MyChatsDto(false, null, []);
        }

        var readable = db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead));
        var answerable = readable.Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsChat));
        var open = db.Chats.AsNoTracking().Where(c => c.EndedAt == null);
        var active = await open.Where(c => c.AgentId == me).Join(readable, c => c.WorkItemId, w => w.Id, (c, w) => new { Chat = c, Item = w })
            .OrderBy(x => x.Chat.StartedAt).Take(ListLimit).ToListAsync(cancellationToken);
        var waiting = await open.Where(c => c.Status == ChatStatus.Waiting && c.RequesterId != me).Join(answerable, c => c.WorkItemId, w => w.Id, (c, w) => new { Chat = c, Item = w })
            .OrderBy(x => x.Chat.WaitingSince).Take(ListLimit).ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync([.. active.Concat(waiting).Select(x => x.Chat.RequesterId).Distinct()], cancellationToken);
        var now = timeProvider.GetUtcNow();
        var until = await db.ChatAvailabilities.AsNoTracking().Where(a => a.PersonId == me && a.Until > now).Select(a => (DateTimeOffset?)a.Until).SingleOrDefaultAsync(cancellationToken);
        return new MyChatsDto(
            true,
            until,
            [
                .. active.Concat(waiting).Select(x => new MyChatDto(
                    x.Item.Id, WorkItem.FormatNumber(x.Item.CoreTypeKey, x.Item.Number), x.Item.Title, x.Chat.Status, NameOf(people, x.Chat.RequesterId), x.Chat.WaitingSince,
                    x.Chat.Status == ChatStatus.Waiting || x.Chat.AgentSeenSequence < x.Chat.LastSequence)),
            ]);
    }

    /// <summary>Makes the caller available for a few minutes more.</summary>
    public async Task<WorkItemError?> BecomeAvailableAsync(CancellationToken cancellationToken)
    {
        if ((await workItems.GetActorAsync(cancellationToken)).PersonId is not { } me)
        {
            return WorkItemError.Forbidden("Only people can answer chats.");
        }

        var until = timeProvider.GetUtcNow() + Chat.LeftAfter;
        if (await db.ChatAvailabilities.Where(a => a.PersonId == me).ExecuteUpdateAsync(set => set.SetProperty(a => a.Until, until), cancellationToken) == 0)
        {
            db.ChatAvailabilities.Add(new ChatAvailability(me, until));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.IsUniqueViolation())
            {
                // Another of their pages did the same just now.
                db.ChangeTracker.Clear();
            }
        }

        return null;
    }

    public async Task StopBeingAvailableAsync(CancellationToken cancellationToken)
    {
        if ((await workItems.GetActorAsync(cancellationToken)).PersonId is { } me)
        {
            await db.ChatAvailabilities.Where(a => a.PersonId == me).ExecuteDeleteAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<GroupRefDto>> ListTeamsAsync(CancellationToken cancellationToken)
    {
        var groups = await directory.GetGroupsAsync(await db.ChatTeams.AsNoTracking().Select(t => t.GroupId).ToListAsync(cancellationToken), cancellationToken);
        return [.. groups.Values.Select(g => new GroupRefDto(g.Id, g.Key, g.Name)).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<WorkItemError?> SetTeamAsync(Guid groupId, bool isOn, CancellationToken cancellationToken)
    {
        if (isOn && !(await directory.GetGroupsAsync([groupId], cancellationToken)).ContainsKey(groupId))
        {
            return WorkItemError.Missing("This group doesn't exist.");
        }

        var team = await db.ChatTeams.SingleOrDefaultAsync(t => t.GroupId == groupId, cancellationToken);
        if (isOn == team is not null)
        {
            return null;
        }

        if (team is null)
        {
            db.ChatTeams.Add(new ChatTeam(groupId));
        }
        else
        {
            db.ChatTeams.Remove(team);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.IsUniqueViolation())
        {
            return WorkItemError.Conflict("Someone else changed this at the same moment. Load it again and retry.");
        }

        LogTeam(logger, groupId, isOn);
        return null;
    }

    /// <summary>Ends a locked chat and tells those who have messages they haven't seen. The caller commits.</summary>
    internal async Task EndCoreAsync(Chat chat, ChatEndReason reason, string typeKey, Guid? actorId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        // Someone's own messages don't count as unseen.
        var unseen = await db.Notes.AsNoTracking()
            .Where(n => n.ChatId == chat.Id)
            .Select(n => new { n.ChatSequence, FromRequester = n.AuthorId == chat.RequesterId })
            .ToListAsync(cancellationToken);
        chat.End(reason, now);
        db.EnqueueEvent(WorkItemEvents.ChatEnded,
            new WorkItemEvents.ChatEndedPayload(
                chat.WorkItemId, chat.Id, typeKey, reason.ToString(),
                unseen.Exists(n => !n.FromRequester && n.ChatSequence > chat.RequesterSeenSequence),
                unseen.Exists(n => n.FromRequester && n.ChatSequence > chat.AgentSeenSequence),
                actorId),
            now);
        await db.SaveChangesAsync(cancellationToken);
        LogEnded(logger, chat.Id, chat.WorkItemId, reason);
    }

    private async Task AddMessageAsync(Chat chat, WorkItem item, Guid author, string body, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var note = Note.InChat(OrderedIds.Next(now), item.Id, body, author, chat.Id, chat.NextSequence(), now);
        await workItems.SaveNoteAsync(note, item.TypeKey, cause: null, cancellationToken);
    }

    /// <summary>Best effort: the chat is theirs either way, and a rule on the ticket may refuse the change.</summary>
    private async Task TakeTicketAsync(Actor actor, Guid id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var item = await db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == id, cancellationToken);
        if (item.AssigneeId is not null || item.AssignmentGroupId is not { } group || !actor.GroupIds.Contains(group))
        {
            return;
        }

        var result = await workItems.UpdateAsync(id, new JsonObject { ["assigneeId"] = actor.PersonId!.Value.ToString("D") }, EntityTag.Format(item.Version), cancellationToken);
        db.ChangeTracker.Clear();
        if (result.Error is not null)
        {
            LogNotAssigned(logger, id);
        }
    }

    /// <summary>The ticket's open chat, locked until the transaction ends, as it is under the lock.</summary>
    private async Task<Chat?> LockOpenAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        var id = await db.Chats.AsNoTracking().Where(c => c.WorkItemId == workItemId && c.EndedAt == null).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
        return id is { } chatId && await db.LockAsync<Chat>(chatId, cancellationToken) is { EndedAt: null } chat ? chat : null;
    }

    private async Task<WorkItem?> ReadAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

    private static bool MayStart(Actor actor, WorkItem item) =>
        actor.PersonId == item.RequesterId && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsComment, item);

    /// <summary>Nobody answers their own request.</summary>
    private static bool MayAnswer(Actor actor, WorkItem item) =>
        actor.PersonId is { } me && me != item.RequesterId && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsChat, item);

    private static bool TakesPart(Actor actor, WorkItem item, Chat chat) =>
        actor.PersonId is { } me
        && (chat.RequesterId == me ? WorkItemAccess.Allows(actor, CorePermissions.WorkItemsComment, item) : chat.AgentId == me && MayAnswer(actor, item));

    /// <summary>Whether chat is on for the ticket's team, and someone who may answer this ticket is available.</summary>
    private async Task<bool> IsAvailableAsync(WorkItem item, CancellationToken cancellationToken)
    {
        if (item.CoreTypeKey is not ("incident" or "service_request") || item.StateCategory is StateCategory.Resolved or StateCategory.Closed
            || item.AssignmentGroupId is not { } group
            || await settings.GetAsync(ServiceDeskSettings.ChatEnabled, cancellationToken) == 0
            || !await db.ChatTeams.AnyAsync(t => t.GroupId == group, cancellationToken))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var available = await db.ChatAvailabilities.AsNoTracking()
            .Where(a => a.Until > now && a.PersonId != item.RequesterId && !db.AssignmentPauses.Any(p => p.PersonId == a.PersonId && (p.Until == null || p.Until > now)))
            .Select(a => a.PersonId)
            .Take(MaxTeamMembers)
            .ToListAsync(cancellationToken);
        if (available.Count == 0)
        {
            return false;
        }

        var members = (await contacts.GetActiveMemberIdsAsync(group, MaxTeamMembers, cancellationToken)).ToHashSet();
        var access = await permissions.GetAsync(available, cancellationToken);
        return access.Any(a => MayAnswer(new Actor(a.Key, members.Contains(a.Key) ? new HashSet<Guid> { group } : new HashSet<Guid>(), a.Value.Permissions), item));
    }

    private async Task<WorkItemChatDto> ToDtoAsync(Actor actor, WorkItem item, int after, CancellationToken cancellationToken)
    {
        var chat = await db.Chats.AsNoTracking().Where(c => c.WorkItemId == item.Id).OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        var canStart = chat is null or { EndedAt: not null } && MayStart(actor, item) && await IsAvailableAsync(item, cancellationToken);
        if (chat is null)
        {
            return new WorkItemChatDto(null, canStart, false, []);
        }

        var notes = await db.Notes.AsNoTracking().Where(n => n.ChatId == chat.Id && n.ChatSequence > after).OrderBy(n => n.ChatSequence).ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync([.. notes.Select(n => n.AuthorId).Append(chat.AgentId).OfType<Guid>().Distinct()], cancellationToken);
        return new WorkItemChatDto(
            new ChatDto(
                chat.Id, chat.Status, chat.EndReason, chat.AgentId is { } agent ? NameOf(people, agent) : null, chat.RequesterId == actor.PersonId, chat.AgentId is not null && chat.AgentId == actor.PersonId,
                chat.StartedAt, chat.EndedAt),
            canStart,
            chat.Status == ChatStatus.Waiting && MayAnswer(actor, item),
            [.. notes.Select(n => new ChatMessageDto(n.ChatSequence!.Value, n.Body, n.AuthorId is { } author ? NameOf(people, author) : "Unknown person", n.AuthorId == actor.PersonId, n.CreatedAt))]);
    }

    private static string NameOf(IReadOnlyDictionary<Guid, PersonInfo> people, Guid id) => people.GetValueOrDefault(id)?.DisplayName ?? "Unknown person";

    private static WorkItemError? Validate(string? text, out string body)
    {
        body = text?.Trim() ?? string.Empty;
        return body.Length switch
        {
            0 => WorkItemError.Invalid("body", "Write a message."),
            > Chat.MessageMaxLength => WorkItemError.Invalid("body", $"A message can have at most {Chat.MessageMaxLength} characters."),
            _ when body.Contains('\0', StringComparison.Ordinal) => WorkItemError.Invalid("body", "A message can't contain null characters."),
            _ => null,
        };
    }

    [LoggerMessage(EventId = 4440, Level = LogLevel.Information, Message = "Chat {ChatId} started on work item {WorkItemId}")]
    private static partial void LogStarted(ILogger logger, Guid chatId, Guid workItemId);

    [LoggerMessage(EventId = 4441, Level = LogLevel.Information, Message = "Chat {ChatId} on work item {WorkItemId} accepted by {PersonId}")]
    private static partial void LogAccepted(ILogger logger, Guid chatId, Guid workItemId, Guid personId);

    [LoggerMessage(EventId = 4442, Level = LogLevel.Information, Message = "Chat {ChatId} on work item {WorkItemId} ended: {Reason}")]
    private static partial void LogEnded(ILogger logger, Guid chatId, Guid workItemId, ChatEndReason reason);

    [LoggerMessage(EventId = 4443, Level = LogLevel.Warning, Message = "Denied {Action} of a chat on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, string action, Guid workItemId);

    [LoggerMessage(EventId = 4444, Level = LogLevel.Information, Message = "Work item {WorkItemId} wasn't assigned to whoever accepted its chat: the change was refused")]
    private static partial void LogNotAssigned(ILogger logger, Guid workItemId);

    [LoggerMessage(EventId = 4445, Level = LogLevel.Information, Message = "Chat of group {GroupId} is on: {IsOn}")]
    private static partial void LogTeam(ILogger logger, Guid groupId, bool isOn);
}
