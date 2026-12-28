using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

/// <summary>
/// A work item's SLA timers for the people who can read the item. ServiceDesk owns row-level access, so it's asked
/// first; an item the caller can't read is reported as not found, exactly like one that doesn't exist.
/// </summary>
public sealed partial class WorkItemSlaService(
    SlaDbContext db,
    IWorkItemVisibility visibility,
    TimeProvider timeProvider,
    ILogger<WorkItemSlaService> logger)
{
    /// <summary>The most work items one list request takes: a full page of the work item list.</summary>
    public const int MaxListed = 100;

    /// <summary>
    /// The timers of several work items, in no particular order. Items the caller can't read are left out, as are
    /// items without an SLA, so the answer doesn't tell those apart.
    /// </summary>
    public async Task<SlaResult<IReadOnlyList<WorkItemSlaDto>>> ListAsync(IReadOnlyCollection<Guid> workItemIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItemIds);
        var wanted = workItemIds.Distinct().ToList();
        if (wanted.Count > MaxListed)
        {
            return SlaError.Invalid("id", $"Ask for at most {MaxListed} work items at a time.");
        }

        if (wanted.Count == 0)
        {
            return new SlaResult<IReadOnlyList<WorkItemSlaDto>>([], null);
        }

        var readable = (await visibility.GetReadableAsync(wanted, cancellationToken)).Select(w => w.Id).ToList();
        var items = await db.Items.AsNoTracking().Where(i => readable.Contains(i.WorkItemId) && i.PolicyId != null).ToListAsync(cancellationToken);
        var ids = items.Select(i => i.WorkItemId).ToList();
        var timers = (await db.Timers.AsNoTracking().Where(t => ids.Contains(t.WorkItemId)).ToListAsync(cancellationToken)).ToLookup(t => t.WorkItemId);
        var calendarIds = timers.SelectMany(g => g).Select(t => t.CalendarId).Distinct().ToList();
        var calendars = await db.Calendars.AsNoTracking().Where(c => calendarIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var now = timeProvider.GetUtcNow();
        LogListed(logger, items.Count, wanted.Count);
        return items.ConvertAll(i => new WorkItemSlaDto(
            i.WorkItemId, i.PolicyKey, i.PolicyName, [.. timers[i.WorkItemId].OrderBy(t => t.Kind).Select(t => ToDto(t, calendars[t.CalendarId], now))]));
    }

    /// <returns>Null when there's no such item or the caller can't read it.</returns>
    public async Task<WorkItemSlaDto?> GetAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await visibility.CanReadAsync(workItemId, cancellationToken))
        {
            LogHidden(logger, workItemId);
            return null;
        }

        var item = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.WorkItemId == workItemId, cancellationToken);
        if (item is null || !item.HasSla)
        {
            return new WorkItemSlaDto(workItemId, null, null, []);
        }

        var timers = await db.Timers.AsNoTracking().Where(t => t.WorkItemId == workItemId).OrderBy(t => t.Kind).ToListAsync(cancellationToken);
        var calendarIds = timers.Select(t => t.CalendarId).Distinct().ToList();
        var calendars = await db.Calendars.AsNoTracking().Where(c => calendarIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var now = timeProvider.GetUtcNow();
        return new WorkItemSlaDto(workItemId, item.PolicyKey, item.PolicyName, [.. timers.Select(t => ToDto(t, calendars[t.CalendarId], now))]);
    }

    internal static SlaTimerDto ToDto(SlaTimer timer, SlaCalendar calendar, DateTimeOffset now)
    {
        var elapsed = timer.State.ElapsedAt(now, CalendarDefinition.Build(calendar));
        var target = (int)timer.Target.TotalMinutes;
        var elapsedMinutes = (int)Math.Floor(elapsed.TotalMinutes);
        var breached = timer.BreachedAt is not null || timer.DueAt <= now;
        return new SlaTimerDto(timer.Kind, timer.Status, target, elapsedMinutes, target - elapsedMinutes, breached,
            timer.StartedAt, timer.DueAt, timer.MetAt, calendar.Key, calendar.Name);
    }

    [LoggerMessage(EventId = 9040, Level = LogLevel.Debug, Message = "SLA of work item {WorkItemId} requested by a caller who can't read it")]
    private static partial void LogHidden(ILogger logger, Guid workItemId);

    [LoggerMessage(EventId = 9041, Level = LogLevel.Debug, Message = "SLA timers listed for {Count} of {Requested} work items")]
    private static partial void LogListed(ILogger logger, int count, int requested);
}
