using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Reminds the approvers of stages that have waited <see cref="ApprovalOptions.ReminderAfter"/> for a decision, by an
/// internal <see cref="WorkItemEvents.ApprovalReminder"/> event that the Notifications module turns into in-app and
/// email notifications. Reminding changes nothing about the approval itself.
/// </summary>
public sealed partial class ApprovalReminderRunner(
    ServiceDeskDbContext db, IOptionsMonitor<ApprovalOptions> options, TimeProvider timeProvider, ILogger<ApprovalReminderRunner> logger)
{
    /// <summary>Approvals reminded per poll; the rest wait for the next one.</summary>
    public const int BatchSize = 100;

    /// <summary>Sends the reminders that are due. Returns how many approvals were reminded.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (settings.MaxReminders == 0)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        var dueBefore = now - settings.ReminderAfter;
        var max = settings.MaxReminders;
        var due = await db.Approvals.AsNoTracking()
            .Where(a => a.Status == ApprovalStatus.Pending && a.RemindersSent < max && (a.LastRemindedAt ?? a.StageStartedAt ?? a.RequestedAt) <= dueBefore)
            .OrderBy(a => a.RequestedAt)
            .Select(a => a.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var reminded = 0;
        foreach (var id in due)
        {
            // Each approval is its own unit: a decision made meanwhile (version conflict) just skips it.
            db.ChangeTracker.Clear();
            var approval = await db.Approvals.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (approval is null || !approval.RemindIfDue(now, settings.ReminderAfter, max))
            {
                continue;
            }

            var stage = approval.CurrentStage;
            var approvers = await db.ApprovalApprovers.AsNoTracking()
                .Where(x => x.ApprovalId == id && x.Stage == stage)
                .Select(x => x.PersonId)
                .ToListAsync(cancellationToken);
            var typeKey = await db.WorkItems.AsNoTracking().Where(w => w.Id == approval.WorkItemId).Select(w => w.TypeKey).SingleOrDefaultAsync(cancellationToken);
            if (approvers.Count == 0 || typeKey is null)
            {
                continue;
            }

            db.EnqueueEvent(WorkItemEvents.ApprovalReminder,
                new WorkItemEvents.ApprovalPayload(approval.WorkItemId, id, typeKey, nameof(ApprovalStatus.Pending), stage, approvers, ActorId: null, approval.RequestedById), now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                reminded++;
                LogReminded(logger, id, stage, approvers.Count, approval.RemindersSent);
            }
            catch (DbUpdateConcurrencyException)
            {
                LogRaced(logger, id);
            }
        }

        db.ChangeTracker.Clear();
        return reminded;
    }

    /// <summary>
    /// Expires pending requests whose stage has waited <see cref="ApprovalOptions.ExpireAfter"/> without a decision,
    /// raising <see cref="WorkItemEvents.ApprovalCompleted"/> with status Expired. Returns how many expired.
    /// </summary>
    public async Task<int> ExpireAsync(CancellationToken cancellationToken)
    {
        if (options.CurrentValue.ExpireAfter is not { } after)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        var dueBefore = now - after;
        var due = await db.Approvals.AsNoTracking()
            .Where(a => a.Status == ApprovalStatus.Pending && (a.StageStartedAt ?? a.RequestedAt) <= dueBefore)
            .OrderBy(a => a.RequestedAt)
            .Select(a => a.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            var approval = await db.Approvals.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (approval is null || !approval.ExpireIfDue(now, after))
            {
                continue;
            }

            var typeKey = await db.WorkItems.AsNoTracking().Where(w => w.Id == approval.WorkItemId).Select(w => w.TypeKey).SingleOrDefaultAsync(cancellationToken);
            if (typeKey is null)
            {
                continue;
            }

            db.EnqueueEvent(WorkItemEvents.ApprovalCompleted,
                new WorkItemEvents.ApprovalPayload(approval.WorkItemId, id, typeKey, nameof(ApprovalStatus.Expired), approval.CurrentStage, [], ActorId: null, approval.RequestedById), now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                expired++;
                LogExpired(logger, id, approval.CurrentStage);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Decided (or cancelled) meanwhile: the decision stands.
                LogRaced(logger, id);
            }
        }

        db.ChangeTracker.Clear();
        return expired;
    }

    [LoggerMessage(EventId = 4324, Level = LogLevel.Information, Message = "Approval {ApprovalId} expired waiting at stage {Stage}")]
    private static partial void LogExpired(ILogger logger, Guid approvalId, int stage);

    [LoggerMessage(EventId = 4320, Level = LogLevel.Information, Message = "Reminded {ApproverCount} approvers of stage {Stage} of approval {ApprovalId} (reminder {Reminder})")]
    private static partial void LogReminded(ILogger logger, Guid approvalId, int stage, int approverCount, int reminder);

    [LoggerMessage(EventId = 4321, Level = LogLevel.Debug, Message = "Approval {ApprovalId} changed while being reminded or expired; skipped")]
    private static partial void LogRaced(ILogger logger, Guid approvalId);
}

/// <summary>Polls for approval reminders and expiries that are due (see <see cref="ApprovalReminderRunner"/>).</summary>
internal sealed partial class ApprovalReminderScheduler(
    IServiceScopeFactory scopeFactory, IOptionsMonitor<ApprovalOptions> options, TimeProvider timeProvider, ILogger<ApprovalReminderScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.RunReminders)
        {
            LogOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<ApprovalReminderRunner>();
                await runner.RunAsync(stoppingToken);
                await runner.ExpireAsync(stoppingToken);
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

            await Task.Delay(options.CurrentValue.ReminderPollInterval, timeProvider, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 4322, Level = LogLevel.Information, Message = "Approval reminders are off in this process (Approvals:RunReminders)")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(EventId = 4323, Level = LogLevel.Error, Message = "Sending approval reminders failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
