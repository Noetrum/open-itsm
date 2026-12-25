using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

/// <summary>A work item's SLA record and its timers, tracked for update, with each timer's calendar.</summary>
internal sealed record TrackedTimers(SlaItem Item, IReadOnlyList<SlaTimer> Timers, IReadOnlyDictionary<Guid, SlaCalendar> Calendars);

/// <summary>
/// Shared by the outbox handler and the breach worker: per-item locking, policy selection and recomputing timers
/// from the recorded events.
/// </summary>
internal sealed partial class SlaTimerEngine(
    SlaDbContext db,
    ITypeSchemaService schemas,
    JsonLogicEvaluator evaluator,
    IOptionsMonitor<SlaOptions> options,
    ILogger<SlaTimerEngine> logger)
{
    /// <summary>Namespace of the module's advisory locks, so they never collide with another module's.</summary>
    private const int LockSpace = 0x534c41;

    /// <summary>
    /// Serializes work on one item's SLA until the current transaction ends, so concurrent events (and the worker)
    /// never interleave reads and writes of the same timers.
    /// </summary>
    public async Task LockAsync(Guid workItemId, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockSpace}, {LockKey(workItemId)})", cancellationToken);

    /// <summary>Like <see cref="LockAsync"/>, but gives up at once when someone else holds the lock.</summary>
    public async Task<bool> TryLockAsync(Guid workItemId, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({LockSpace}, {LockKey(workItemId)}) AS \"Value\"").SingleAsync(cancellationToken);

    /// <summary>
    /// The first enabled policy for the item's type (or an ancestor type) whose condition holds, by order then key.
    /// A condition that can't be evaluated doesn't match (fail closed) and is logged.
    /// </summary>
    public async Task<SlaPolicy?> SelectPolicyAsync(WorkItemSnapshot item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        // List<T>.Contains keeps EF on the translatable path.
        var lineage = ((await schemas.GetTypeAsync(item.TypeKey, cancellationToken))?.Lineage ?? [item.TypeKey]).ToList();
        var candidates = await db.Policies.AsNoTracking()
            .Where(p => p.IsEnabled && lineage.Contains(p.TypeKey))
            .OrderBy(p => p.Order).ThenBy(p => p.Key)
            .ToListAsync(cancellationToken);

        foreach (var policy in candidates)
        {
            try
            {
                if (policy.Condition is null || evaluator.IsTruthy(policy.Condition, new EvaluationContext(item.Record)))
                {
                    return policy;
                }
            }
            catch (JsonLogicException ex)
            {
                LogConditionFailed(logger, policy.Key, item.Id, ex.Message);
            }
        }

        return null;
    }

    /// <summary>Recomputes the item's timers from its recorded events. Null when the item has no timers.</summary>
    public async Task<TrackedTimers?> RecomputeAsync(Guid workItemId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.WorkItemId == workItemId, cancellationToken);
        if (item is null || !item.HasSla)
        {
            return null;
        }

        var timers = await db.Timers.Where(t => t.WorkItemId == workItemId).ToListAsync(cancellationToken);
        if (timers.Count == 0)
        {
            return null;
        }

        var events = (await db.ItemEvents.AsNoTracking()
                .Where(e => e.WorkItemId == workItemId)
                .OrderBy(e => e.OccurredAt).ThenBy(e => e.EventId)
                .ToListAsync(cancellationToken))
            .Select(e => new ClockEvent(e.OccurredAt, e.Kind, e.Category))
            .ToList();
        var calendarIds = timers.Select(t => t.CalendarId).Distinct().ToList();
        var calendars = await db.Calendars.AsNoTracking().Where(c => calendarIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var warning = options.CurrentValue.WarningFraction;
        foreach (var timer in timers)
        {
            var calendar = CalendarDefinition.Build(calendars[timer.CalendarId]);
            timer.Apply(SlaClock.Compute(timer.Kind, item.StartedAt, item.InitialCategory, events, timer.Target, warning, calendar), now);
        }

        return new TrackedTimers(item, timers, calendars);
    }

    /// <summary>Spreads item ids over the lock space; a collision only means two items briefly wait for each other.</summary>
    internal static int LockKey(Guid workItemId)
    {
        Span<byte> bytes = stackalloc byte[16];
        workItemId.TryWriteBytes(bytes);
        return BitConverter.ToInt32(bytes[8..12]) ^ BitConverter.ToInt32(bytes[12..]);
    }

    [LoggerMessage(EventId = 9020, Level = LogLevel.Warning, Message = "The condition of SLA policy {PolicyKey} failed for work item {WorkItemId}, so the policy doesn't apply: {Error}")]
    private static partial void LogConditionFailed(ILogger logger, string policyKey, Guid workItemId, string error);
}
