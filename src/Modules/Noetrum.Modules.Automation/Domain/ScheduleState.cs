namespace Noetrum.Modules.Automation.Domain;

/// <summary>
/// When a scheduled rule last ran. Kept apart from the rule so the scheduler's bookkeeping doesn't change the rule's
/// ETag under an administrator who is editing it.
/// </summary>
public sealed class ScheduleState(Guid ruleId, DateTimeOffset lastRunAt)
{
    public Guid RuleId { get; private init; } = ruleId;

    public DateTimeOffset LastRunAt { get; private init; } = lastRunAt;

    /// <summary>
    /// Where the next turn resumes in the rule's matches (ordered by last change, then id): the last one this turn
    /// looked at. Null to start from the beginning. Without it, items the rule had already handled could fill every
    /// turn's candidates and keep later matches waiting forever.
    /// </summary>
    public DateTimeOffset? CursorUpdatedAt { get; private set; }

    public Guid? CursorId { get; private set; }

    public void ResetCursor() => (CursorUpdatedAt, CursorId) = (null, null);
}
