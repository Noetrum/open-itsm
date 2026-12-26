namespace Noetrum.Modules.Sla.Domain;

/// <summary>Which target a timer measures.</summary>
/// <remarks>A code vocabulary that may grow (for example, next-response timers): clients must tolerate unknown values.</remarks>
public enum SlaTimerKind
{
    /// <summary>Time to the first response.</summary>
    Response = 0,

    /// <summary>Time to resolution, paused while the item is Pending.</summary>
    Resolution = 1,
}

/// <summary>Whether a timer is counting.</summary>
/// <remarks>A code vocabulary that may grow: clients must tolerate unknown values. Breaches are reported separately.</remarks>
public enum SlaTimerStatus
{
    Running = 0,

    /// <summary>Not counting while the item is Pending.</summary>
    Paused = 1,

    /// <summary>The response was given or the item resolved. A reopened item's resolution timer runs again.</summary>
    Met = 2,
}

/// <summary>
/// One SLA timer of one work item. Its target and calendar are fixed when the item is created; its state is
/// recomputed from the item's events (see <see cref="SlaClock"/>). <see cref="WarnedAt"/> and
/// <see cref="BreachedAt"/> are set once, so each timer warns and breaches at most once.
/// </summary>
public sealed class SlaTimer
{
    public SlaTimer(Guid id, Guid workItemId, SlaTimerKind kind, TimeSpan target, Guid calendarId, DateTimeOffset startedAt)
    {
        Id = id;
        WorkItemId = workItemId;
        Kind = kind;
        Target = target;
        CalendarId = calendarId;
        StartedAt = startedAt;
        UpdatedAt = startedAt;
    }

    public Guid Id { get; private init; }

    public Guid WorkItemId { get; private init; }

    public SlaTimerKind Kind { get; private init; }

    /// <summary>Business time allowed.</summary>
    public TimeSpan Target { get; private init; }

    public Guid CalendarId { get; private init; }

    public DateTimeOffset StartedAt { get; private init; }

    public SlaTimerStatus Status { get; private set; }

    /// <summary>Business time used before <see cref="RunningSince"/>, or in total when not running.</summary>
    public TimeSpan ElapsedBefore { get; private set; }

    public DateTimeOffset? RunningSince { get; private set; }

    public DateTimeOffset? MetAt { get; private set; }

    /// <summary>When the target was or will be reached (see <see cref="TimerState.DueAt"/>).</summary>
    public DateTimeOffset? DueAt { get; private set; }

    public DateTimeOffset? WarnAt { get; private set; }

    /// <summary>When the warning was handled (whether or not an event was sent).</summary>
    public DateTimeOffset? WarnedAt { get; private set; }

    /// <summary>When the target was passed, once the breach has been recorded.</summary>
    public DateTimeOffset? BreachedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public TimerState State => new(Status, ElapsedBefore, RunningSince, MetAt, DueAt, WarnAt);

    public void Apply(TimerState state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state == State)
        {
            return;
        }

        Status = state.Status;
        ElapsedBefore = state.ElapsedBefore;
        RunningSince = state.RunningSince;
        MetAt = state.MetAt;
        DueAt = state.DueAt;
        WarnAt = state.WarnAt;
        UpdatedAt = now;
    }

    public void MarkWarned(DateTimeOffset now) => WarnedAt ??= now;

    /// <summary>Records the breach at the instant the target was passed.</summary>
    public void MarkBreached(DateTimeOffset at) => BreachedAt ??= at;
}
