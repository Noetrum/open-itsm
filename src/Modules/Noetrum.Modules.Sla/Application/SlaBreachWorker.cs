using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

/// <summary>
/// Finds timers that reached their warning threshold or target, records it and emits <c>sla.warning</c> and
/// <c>sla.breached</c> through the outbox (in the same transaction, so each is emitted exactly once per timer).
/// Before deciding, each item's timers are recomputed against the current calendar, so a holiday added since the
/// last event never causes a false breach. Items another instance (or an event) is working on are skipped and
/// picked up on the next poll. Also prunes events recorded for items it never saw created.
/// </summary>
public sealed partial class SlaBreachWorker(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<SlaOptions> options,
    TimeProvider timeProvider,
    ILogger<SlaBreachWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.CurrentValue.RunWorker)
        {
            LogWorkerOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var checkedItems = 0;
            try
            {
                checkedItems = await CheckBatchAsync(stoppingToken);
                if (timeProvider.GetUtcNow() - _lastPruned >= PruneInterval)
                {
                    await PruneAsync(stoppingToken);
                    _lastPruned = timeProvider.GetUtcNow();
                }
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

            if (checkedItems < options.CurrentValue.BatchSize)
            {
                await Task.Delay(options.CurrentValue.PollInterval, timeProvider, stoppingToken);
            }
        }
    }

    /// <summary>Checks one batch of work items with a due warning or breach. Returns how many items were checked.</summary>
    public async Task<int> CheckBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlaDbContext>();
        var engine = scope.ServiceProvider.GetRequiredService<SlaTimerEngine>();
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var due = await db.Timers.AsNoTracking()
            .Where(t => (t.WarnedAt == null && t.WarnAt <= now) || (t.BreachedAt == null && t.DueAt <= now))
            .Select(t => t.WorkItemId)
            .Distinct()
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        var checkedItems = 0;
        foreach (var workItemId in due)
        {
            if (!await engine.TryLockAsync(workItemId, cancellationToken))
            {
                LogBusy(logger, workItemId);
                continue;
            }

            checkedItems++;
            if (await engine.RecomputeAsync(workItemId, now, cancellationToken) is not { } tracked)
            {
                continue;
            }

            foreach (var timer in tracked.Timers)
            {
                Check(db, tracked.Item, timer, now);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return checkedItems;
    }

    private void Check(SlaDbContext db, SlaItem item, SlaTimer timer, DateTimeOffset now)
    {
        var breached = timer.BreachedAt is null && timer.DueAt is { } dueAt && dueAt <= now;
        var open = timer.Status != SlaTimerStatus.Met;
        if (timer.WarnedAt is null && timer.WarnAt <= now)
        {
            timer.MarkWarned(now);

            // A warning is only news while the timer is open and not already breached (say, after downtime).
            if (open && !breached && timer.DueAt is { } warnDue)
            {
                db.EnqueueEvent(SlaEvents.Warning, Payload(item, timer, warnDue), now);
                LogWarned(logger, item.WorkItemId, timer.Kind, warnDue);
            }
        }

        if (breached && timer.DueAt is { } breachAt)
        {
            timer.MarkBreached(breachAt);

            // A timer met late is still recorded as breached, but there's nobody left to alert.
            if (open)
            {
                db.EnqueueEvent(SlaEvents.Breached, Payload(item, timer, breachAt), now);
            }

            LogBreached(logger, item.WorkItemId, timer.Kind, breachAt, open);
        }
    }

    private static SlaEvents.TimerPayload Payload(SlaItem item, SlaTimer timer, DateTimeOffset dueAt) =>
        new(item.WorkItemId, timer.Id, timer.Kind.ToString(), item.TypeKey, item.PolicyKey ?? string.Empty, dueAt);

    /// <summary>Deletes recorded events of items the module never saw created, past their retention.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlaDbContext>();
        var cutoff = timeProvider.GetUtcNow() - options.CurrentValue.OrphanEventRetention;
        var pruned = await db.ItemEvents
            .Where(e => e.OccurredAt < cutoff && !db.Items.Any(i => i.WorkItemId == e.WorkItemId))
            .ExecuteDeleteAsync(cancellationToken);
        if (pruned > 0)
        {
            LogPruned(logger, pruned);
        }

        return pruned;
    }

    [LoggerMessage(EventId = 9100, Level = LogLevel.Information, Message = "SLA breach worker is off in this process (Sla:RunWorker)")]
    private static partial void LogWorkerOff(ILogger logger);

    [LoggerMessage(EventId = 9101, Level = LogLevel.Error, Message = "SLA breach check failed")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Information, Message = "SLA {Timer} timer of work item {WorkItemId} reached its warning threshold; due at {DueAt}")]
    private static partial void LogWarned(ILogger logger, Guid workItemId, SlaTimerKind timer, DateTimeOffset dueAt);

    [LoggerMessage(EventId = 9103, Level = LogLevel.Warning, Message = "SLA {Timer} timer of work item {WorkItemId} breached at {BreachedAt} (still open: {Open})")]
    private static partial void LogBreached(ILogger logger, Guid workItemId, SlaTimerKind timer, DateTimeOffset breachedAt, bool open);

    [LoggerMessage(EventId = 9104, Level = LogLevel.Debug, Message = "Work item {WorkItemId} is busy; its SLA timers are checked on the next poll")]
    private static partial void LogBusy(ILogger logger, Guid workItemId);

    [LoggerMessage(EventId = 9105, Level = LogLevel.Information, Message = "Pruned {Count} SLA events of untracked work items")]
    private static partial void LogPruned(ILogger logger, int count);
}
