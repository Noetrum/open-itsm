namespace Noetrum.Modules.Automation.Domain;

/// <summary>
/// When a scheduled rule last ran. Kept apart from the rule so the scheduler's bookkeeping doesn't change the rule's
/// ETag under an administrator who is editing it.
/// </summary>
public sealed class ScheduleState(Guid ruleId, DateTimeOffset lastRunAt)
{
    public Guid RuleId { get; private init; } = ruleId;

    public DateTimeOffset LastRunAt { get; private init; } = lastRunAt;
}
