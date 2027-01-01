using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed class LiveChatOptions
{
    public const string SectionName = "LiveChat";

    /// <summary>Whether this process ends chats that someone left or nobody answered.</summary>
    public bool RunSweeper { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);

    public bool IsValid() => PollInterval >= TimeSpan.FromSeconds(1) && PollInterval <= TimeSpan.FromMinutes(5);
}

/// <summary>Ends chats nobody answered, whose requester left or whose ticket was closed, and lets others answer when the agent left.</summary>
public sealed partial class ChatSweeper(ServiceDeskDbContext db, ChatService chats, ISystemSettings settings, TimeProvider timeProvider, ILogger<ChatSweeper> logger)
{
    private const int BatchSize = 100;

    /// <returns>How many chats were changed.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var leftBefore = now - Chat.LeftAfter;
        var waitingBefore = now - TimeSpan.FromMinutes(await settings.GetAsync(ServiceDeskSettings.ChatMinutesToAnswer, cancellationToken));
        var due = await db.Chats.AsNoTracking()
            .Where(c => c.EndedAt == null)
            .Where(c => c.RequesterSeenAt <= leftBefore
                || (c.Status == ChatStatus.Waiting && c.WaitingSince <= waitingBefore)
                || (c.Status == ChatStatus.Active && c.AgentSeenAt <= leftBefore)
                || db.WorkItems.Any(w => w.Id == c.WorkItemId && w.StateCategory == StateCategory.Closed))
            .OrderBy(c => c.StartedAt)
            .Select(c => c.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Looked at again under the lock: someone may have answered, come back or ended it meanwhile.
            var chat = await db.LockAsync<Chat>(id, cancellationToken);
            var item = await db.WorkItems.AsNoTracking().Where(w => w.Id == chat.WorkItemId).Select(w => new { w.TypeKey, w.StateCategory }).SingleAsync(cancellationToken);
            ChatEndReason? reason = chat switch
            {
                { EndedAt: not null } => null,
                _ when item.StateCategory == StateCategory.Closed => ChatEndReason.TicketClosed,
                _ when chat.RequesterSeenAt <= leftBefore => ChatEndReason.RequesterLeft,
                { Status: ChatStatus.Waiting } when chat.WaitingSince <= waitingBefore => ChatEndReason.Unanswered,
                _ => null,
            };
            if (reason is { } why)
            {
                await chats.EndCoreAsync(chat, why, item.TypeKey, actorId: null, cancellationToken);
            }
            else if (chat is { EndedAt: null, Status: ChatStatus.Active } && chat.AgentSeenAt <= leftBefore)
            {
                chat.WaitAgain(now);
                await db.SaveChangesAsync(cancellationToken);
                LogWaitsAgain(logger, id);
            }
            else
            {
                continue;
            }

            await transaction.CommitAsync(cancellationToken);
            changed++;
        }

        db.ChangeTracker.Clear();
        return changed;
    }

    [LoggerMessage(EventId = 4450, Level = LogLevel.Information, Message = "Chat {ChatId} waits for an answer again: the agent left")]
    private static partial void LogWaitsAgain(ILogger logger, Guid chatId);
}

internal sealed partial class ChatSweepScheduler(
    IServiceScopeFactory scopeFactory, IOptions<LiveChatOptions> options, TimeProvider timeProvider, ILogger<ChatSweepScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.RunSweeper)
        {
            LogOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ChatSweeper>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Top-level loop of a background service: log and keep polling (e.g. database briefly unavailable).
                LogPollFailed(logger, ex);
            }

            await Task.Delay(options.Value.PollInterval, timeProvider, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 4451, Level = LogLevel.Information, Message = "Chats aren't ended in this process (LiveChat:RunSweeper)")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(EventId = 4452, Level = LogLevel.Error, Message = "Looking for chats to end failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
