namespace Noetrum.Modules.Sla.Contracts;

/// <summary>SLA results over work items another module chose (and checked the caller may report on).</summary>
public interface ISlaStatistics
{
    /// <summary>The most work items one call takes; reports over more should narrow their filter.</summary>
    const int MaxItems = 50_000;

    /// <summary>
    /// Counts the timers of <paramref name="workItemIds"/> by kind. Only counts leave the module. Items without timers
    /// add nothing. At most <see cref="MaxItems"/> ids.
    /// </summary>
    Task<IReadOnlyList<SlaTimerCounts>> CountAsync(IReadOnlyCollection<Guid> workItemIds, CancellationToken cancellationToken);
}

/// <param name="Timer"><c>Response</c> or <c>Resolution</c>; more kinds may be added, so tolerate unknown values.</param>
/// <param name="MetInTime">Met before the target.</param>
/// <param name="Missed">Past the target, whether met late or not met yet.</param>
/// <param name="InProgress">Not met and still within the target (running or paused).</param>
/// <param name="Overdue">Past the target and still not met (a subset of <paramref name="Missed"/>).</param>
public sealed record SlaTimerCounts(string Timer, int MetInTime, int Missed, int InProgress, int Overdue);
