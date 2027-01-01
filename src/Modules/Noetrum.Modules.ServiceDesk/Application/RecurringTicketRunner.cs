using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Creates the recurring tickets that are due.</summary>
public sealed partial class RecurringTicketRunner(ServiceDeskDbContext db, WorkItemService workItems, TimeProvider timeProvider, ILogger<RecurringTicketRunner> logger)
{
    /// <summary>Names the schedule as what created the ticket, in the audit log and in events.</summary>
    public const string RuleKey = "recurring-tickets";

    /// <summary>Tickets per poll; the rest wait for the next one.</summary>
    public const int BatchSize = 50;

    /// <summary>Returns how many tickets were created.</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var due = await db.RecurringTicketStates.AsNoTracking()
            .Where(s => s.NextRunAt <= now)
            .OrderBy(s => s.NextRunAt)
            .Select(s => s.RecurringTicketId)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var created = 0;
        foreach (var id in due)
        {
            try
            {
                created += await RunAsync(id, now, cancellationToken) ? 1 : 0;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another server took this turn, or someone is changing the schedule.
                LogRaced(logger, id);
            }
            catch (DbUpdateException ex)
            {
                // Still due, so the next poll tries again. The others don't wait for it.
                LogNotSaved(logger, ex, id);
            }
        }

        db.ChangeTracker.Clear();
        return created;
    }

    private async Task<bool> RunAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var recurring = await db.RecurringTickets.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var state = await db.RecurringTicketStates.SingleOrDefaultAsync(s => s.RecurringTicketId == id, cancellationToken);
        if (recurring is null || state is null || state.NextRunAt is null || state.NextRunAt > now)
        {
            return false;
        }

        // Turns missed while the app was down are made up for by one ticket, not one each.
        var next = recurring.IsEnabled ? recurring.Recurrence.Next(now) : null;
        if (!recurring.IsEnabled)
        {
            state.Plan(null);
            await db.SaveChangesAsync(cancellationToken);
            return false;
        }

        if (recurring.SkipWhileOpen && state.LastWorkItemId is { } last
            && await db.WorkItems.AsNoTracking().AnyAsync(w => w.Id == last && w.StateCategory != StateCategory.Resolved && w.StateCategory != StateCategory.Closed, cancellationToken))
        {
            state.NotCreated("Left out: the last ticket is still open.", now, next);
            await db.SaveChangesAsync(cancellationToken);
            LogSkipped(logger, id, last, next);
            return false;
        }

        using var actor = AuditActorScope.Begin(AuditActor.Automation(RuleKey));
        var ticket = RecurringTicketService.TicketOf(recurring, now);
        var requester = ticket.RequesterId!.Value;
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await workItems.ValidateRequesterAsync(requester, me: Guid.Empty, errors, cancellationToken);

        // As with automation rules, there's no person behind it: the requester is recorded as the creator, and the audit log names the schedule.
        var result = await workItems.CreateCoreAsync(
            new WorkItemService.NewWorkItem(ticket.TypeKey, ticket.Title, ticket.Description, ticket.Priority, requester, requester, ticket.AssignmentGroupId, ticket.AssigneeId, ticket.Ext)
            {
                Itil = ticket.ItilValues(),
                OnSaving = workItemId => state.Created(workItemId, now, next),
            },
            errors,
            new EventCause(RuleKey, Depth: 0),
            cancellationToken);
        if (result.Error is not { } error)
        {
            LogCreated(logger, id, result.Value!.Item.Id, next);
            return true;
        }

        // Something it relies on changed since it was saved, such as a requester who left.
        db.ChangeTracker.Clear();
        db.RecurringTicketStates.Attach(state);
        state.NotCreated(string.Join(" ", error.Errors.Values.SelectMany(m => m)), now, next);
        await db.SaveChangesAsync(cancellationToken);
        LogFailed(logger, id, string.Join(", ", error.Errors.Keys), next);
        return false;
    }

    [LoggerMessage(EventId = 4245, Level = LogLevel.Information, Message = "Recurring ticket {RecurringTicketId} created work item {WorkItemId}; next at {NextRunAt}")]
    private static partial void LogCreated(ILogger logger, Guid recurringTicketId, Guid workItemId, DateTimeOffset? nextRunAt);

    [LoggerMessage(EventId = 4246, Level = LogLevel.Information, Message = "Recurring ticket {RecurringTicketId} left out a turn: work item {WorkItemId} is still open; next at {NextRunAt}")]
    private static partial void LogSkipped(ILogger logger, Guid recurringTicketId, Guid workItemId, DateTimeOffset? nextRunAt);

    [LoggerMessage(EventId = 4247, Level = LogLevel.Warning, Message = "Recurring ticket {RecurringTicketId} couldn't be created because of: {Fields}; next at {NextRunAt}")]
    private static partial void LogFailed(ILogger logger, Guid recurringTicketId, string fields, DateTimeOffset? nextRunAt);

    [LoggerMessage(EventId = 4248, Level = LogLevel.Debug, Message = "Recurring ticket {RecurringTicketId} changed while it was being created; skipped")]
    private static partial void LogRaced(ILogger logger, Guid recurringTicketId);

    [LoggerMessage(EventId = 4249, Level = LogLevel.Error, Message = "Recurring ticket {RecurringTicketId} couldn't be saved; it's tried again")]
    private static partial void LogNotSaved(ILogger logger, Exception exception, Guid recurringTicketId);
}

/// <summary>Polls for recurring tickets that are due (see <see cref="RecurringTicketRunner"/>).</summary>
internal sealed partial class RecurringTicketScheduler(
    IServiceScopeFactory scopeFactory, IOptions<RecurringTicketOptions> options, TimeProvider timeProvider, ILogger<RecurringTicketScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.RunScheduler)
        {
            LogOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RecurringTicketRunner>().RunDueAsync(stoppingToken);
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

    [LoggerMessage(EventId = 4250, Level = LogLevel.Information, Message = "Recurring tickets are off in this process (RecurringTickets:RunScheduler)")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(EventId = 4251, Level = LogLevel.Error, Message = "Creating recurring tickets failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
