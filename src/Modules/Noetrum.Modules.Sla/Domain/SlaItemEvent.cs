using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Sla.Domain;

/// <summary>
/// A work item event recorded for SLA clocks, keyed by the outbox message id so a repeat delivery is recorded once.
/// Timers are replayed from these, so events delivered out of order still give the right result.
/// </summary>
public sealed class SlaItemEvent
{
    public SlaItemEvent(Guid eventId, Guid workItemId, DateTimeOffset occurredAt, ClockEventKind kind, StateCategory? category)
    {
        EventId = eventId;
        WorkItemId = workItemId;
        OccurredAt = occurredAt;
        Kind = kind;
        Category = category;
    }

    public Guid EventId { get; private init; }

    public Guid WorkItemId { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    public ClockEventKind Kind { get; private init; }

    public StateCategory? Category { get; private init; }
}
