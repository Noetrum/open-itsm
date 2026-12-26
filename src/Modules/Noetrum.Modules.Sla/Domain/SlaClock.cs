using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Sla.Domain;

/// <summary>Something that happened to a work item that matters to its SLA clocks.</summary>
/// <param name="Category">The new state category, for <see cref="ClockEventKind.StateChanged"/>.</param>
public sealed record ClockEvent(DateTimeOffset At, ClockEventKind Kind, StateCategory? Category = null);

/// <summary>Kinds of <see cref="ClockEvent"/>.</summary>
public enum ClockEventKind
{
    /// <summary>The item moved to a status in another (or the same) state category.</summary>
    StateChanged = 0,

    /// <summary>Someone other than the requester added a public note.</summary>
    Responded = 1,
}

/// <summary>A timer's state as replayed from its item's events. Independent of the current time.</summary>
/// <param name="ElapsedBefore">Business time used before <paramref name="RunningSince"/> (or in total, when not running).</param>
/// <param name="RunningSince">When the current running stretch began; null while paused or met.</param>
/// <param name="MetAt">When the timer was (last) met.</param>
/// <param name="DueAt">
/// When the target was reached while running (a breach), or, while running, when it will be. Null while paused or met
/// within target, and when the calendar can't reach it.
/// </param>
/// <param name="WarnAt">The same for the warning threshold; null when warnings are off.</param>
public sealed record TimerState(
    SlaTimerStatus Status, TimeSpan ElapsedBefore, DateTimeOffset? RunningSince, DateTimeOffset? MetAt, DateTimeOffset? DueAt, DateTimeOffset? WarnAt)
{
    /// <summary>Business time used up to <paramref name="now"/>.</summary>
    public TimeSpan ElapsedAt(DateTimeOffset now, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return ElapsedBefore + (RunningSince is { } since ? calendar.Between(since, now) : TimeSpan.Zero);
    }
}

/// <summary>
/// Replays a work item's events into the state of one SLA timer. Pure: the same events always give the same state,
/// whatever order they were delivered in, so handlers can simply record events and recompute.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Both timers start when the item is created.</item>
/// <item>Response is met by the first public note from someone other than the requester, or the first move out of the
/// New category (taking the item on, asking the requester something, resolving it). An item created outside New is
/// met at once.</item>
/// <item>Resolution runs in New and Active, pauses in Pending, and is met in Resolved or Closed. Reopening resumes it
/// with the time already used; it's then met again at the next resolution, which becomes its met time.</item>
/// <item>Meeting a timer exactly at its target is in time.</item>
/// </list>
/// </remarks>
public static class SlaClock
{
    public static TimerState Compute(
        SlaTimerKind kind,
        DateTimeOffset start,
        StateCategory initialCategory,
        IEnumerable<ClockEvent> events,
        TimeSpan target,
        double warningFraction,
        BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(calendar);
        if (target <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(target), "The target must be positive.");
        }

        // Events are ordered by time; anything stamped before the start (clock skew) counts from the start.
        var ordered = events.Select(e => e.At < start ? e with { At = start } : e).OrderBy(e => e.At).ToList();
        var (phases, status, metAt) = kind == SlaTimerKind.Response
            ? ResponsePhases(start, initialCategory, ordered)
            : ResolutionPhases(start, initialCategory, ordered);

        var warning = warningFraction is > 0 and < 1 ? TimeSpan.FromTicks((long)(target.Ticks * warningFraction)) : (TimeSpan?)null;
        var elapsed = TimeSpan.Zero;
        DateTimeOffset? runningSince = null;
        DateTimeOffset? dueAt = null;
        DateTimeOffset? warnAt = null;
        foreach (var (from, to) in phases)
        {
            dueAt ??= Crossing(target);
            warnAt ??= warning is { } w ? Crossing(w) : null;
            if (to is { } end)
            {
                elapsed += calendar.Between(from, end);
            }
            else
            {
                runningSince = from;
            }

            // The instant the threshold is reached in this running stretch: within it when it ended, or projected
            // when it's still running. Reaching it exactly when the stretch ends is in time.
            DateTimeOffset? Crossing(TimeSpan threshold)
            {
                var at = calendar.Add(from, threshold - elapsed);
                return at is { } instant && (to is null || instant < to) ? instant : null;
            }
        }

        return new TimerState(status, elapsed, runningSince, metAt, dueAt, warnAt);
    }

    private static (List<(DateTimeOffset From, DateTimeOffset? To)> Phases, SlaTimerStatus Status, DateTimeOffset? MetAt) ResponsePhases(
        DateTimeOffset start, StateCategory initial, List<ClockEvent> events)
    {
        if (initial != StateCategory.New)
        {
            return ([], SlaTimerStatus.Met, start);
        }

        var met = events.FirstOrDefault(e => e.Kind == ClockEventKind.Responded || (e.Kind == ClockEventKind.StateChanged && e.Category is not null and not StateCategory.New));
        return met is null
            ? ([(start, null)], SlaTimerStatus.Running, null)
            : ([(start, met.At)], SlaTimerStatus.Met, met.At);
    }

    private static (List<(DateTimeOffset From, DateTimeOffset? To)> Phases, SlaTimerStatus Status, DateTimeOffset? MetAt) ResolutionPhases(
        DateTimeOffset start, StateCategory initial, List<ClockEvent> events)
    {
        var phases = new List<(DateTimeOffset From, DateTimeOffset? To)>();
        var category = initial;
        var since = start;
        DateTimeOffset? metAt = IsStopped(initial) ? start : null;
        foreach (var change in events.Where(e => e.Kind == ClockEventKind.StateChanged && e.Category is not null))
        {
            var next = change.Category!.Value; // Filtered to events with a category just above.
            if (IsRunning(category) && !IsRunning(next))
            {
                phases.Add((since, change.At));
            }
            else if (!IsRunning(category) && IsRunning(next))
            {
                since = change.At;
            }

            if (!IsStopped(category) && IsStopped(next))
            {
                metAt = change.At;
            }

            category = next;
        }

        if (IsRunning(category))
        {
            phases.Add((since, null));
            return (phases, SlaTimerStatus.Running, null);
        }

        return (phases, IsStopped(category) ? SlaTimerStatus.Met : SlaTimerStatus.Paused, IsStopped(category) ? metAt : null);
    }

    private static bool IsRunning(StateCategory category) => category is StateCategory.New or StateCategory.Active;

    private static bool IsStopped(StateCategory category) => category is StateCategory.Resolved or StateCategory.Closed;
}
