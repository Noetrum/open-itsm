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
}
