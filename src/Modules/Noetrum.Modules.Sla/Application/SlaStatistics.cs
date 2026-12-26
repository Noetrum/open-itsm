using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

internal sealed class SlaStatistics(SlaDbContext db, TimeProvider time) : ISlaStatistics
{
    public async Task<IReadOnlyList<SlaTimerCounts>> CountAsync(IReadOnlyCollection<Guid> workItemIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workItemIds);
        if (workItemIds.Count > ISlaStatistics.MaxItems)
        {
            throw new ArgumentException($"At most {ISlaStatistics.MaxItems} work items per call.", nameof(workItemIds));
        }

        if (workItemIds.Count == 0)
        {
            return [];
        }

        var ids = workItemIds.ToArray();
        var now = time.GetUtcNow();
        // DueAt is set only once the target is (or, while running, will be) crossed, so a met timer with a DueAt was
        // late, and a running one past its DueAt is late even before the breach sweep records it.
        var rows = await db.Timers.AsNoTracking()
            .Where(t => ids.Contains(t.WorkItemId))
            .GroupBy(t => t.Kind)
            .Select(g => new
            {
                Kind = g.Key,
                MetInTime = g.Count(t => t.Status == SlaTimerStatus.Met && t.BreachedAt == null && t.DueAt == null),
                Missed = g.Count(t => t.BreachedAt != null || (t.Status == SlaTimerStatus.Met && t.DueAt != null) || (t.Status != SlaTimerStatus.Met && t.DueAt <= now)),
                Overdue = g.Count(t => t.Status != SlaTimerStatus.Met && (t.BreachedAt != null || t.DueAt <= now)),
                InProgress = g.Count(t => t.Status != SlaTimerStatus.Met && t.BreachedAt == null && !(t.DueAt <= now)),
            })
            .ToListAsync(cancellationToken);

        return [.. rows.OrderBy(r => r.Kind).Select(r => new SlaTimerCounts(r.Kind.ToString(), r.MetInTime, r.Missed, r.InProgress, r.Overdue))];
    }
}
