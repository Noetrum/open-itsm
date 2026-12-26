namespace Noetrum.Modules.Automation.Domain;

/// <summary>What happened when a rule matched an event. Not audited: this is the automation log itself.</summary>
public enum RunStatus
{
    Running = 0,
    Succeeded = 1,
    Failed = 2,

    /// <summary>The loop guard stopped the rule.</summary>
    Skipped = 3,
}

/// <summary>
/// One rule reacting to one outbox message. Unique per message and rule, which makes redelivered messages
/// idempotent: finished runs aren't repeated and a run interrupted mid-way resumes after its last completed action.
/// </summary>
public sealed class AutomationRun
{
    public const int DetailMaxLength = 2000;

    public AutomationRun(Guid id, Guid ruleId, string ruleKey, Guid messageId, string eventType, Guid workItemId, int depth, DateTimeOffset startedAt)
    {
        Id = id;
        RuleId = ruleId;
        RuleKey = ruleKey;
        MessageId = messageId;
        EventType = eventType;
        WorkItemId = workItemId;
        Depth = depth;
        StartedAt = startedAt;
    }

    public Guid Id { get; private init; }

    public Guid RuleId { get; private init; }

    public string RuleKey { get; private init; }

    public Guid MessageId { get; private init; }

    public string EventType { get; private init; }

    public Guid WorkItemId { get; private init; }

    /// <summary>The rule that started this chain of automation: this run's own rule at step 1.</summary>
    public string? RootRule { get; init; }

    /// <summary>The automation step this run is (1 when reacting to a person's change).</summary>
    public int Depth { get; private init; }

    public RunStatus Status { get; private set; } = RunStatus.Running;

    public int CompletedActions { get; private set; }

    /// <summary>Why it failed or was skipped, and ids of items it created.</summary>
    public string? Detail { get; private set; }

    public DateTimeOffset StartedAt { get; private init; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public bool IsFinished => Status != RunStatus.Running;

    public void ActionCompleted(string? note)
    {
        CompletedActions++;
        if (note is not null)
        {
            AppendDetail(note);
        }
    }

    public void Finish(RunStatus status, string? detail, DateTimeOffset now)
    {
        if (status == RunStatus.Running)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "A run finishes in a final status.");
        }

        Status = status;
        if (detail is not null)
        {
            AppendDetail(detail);
        }

        FinishedAt = now;
    }

    private void AppendDetail(string text)
    {
        var combined = Detail is null ? text : $"{Detail} {text}";
        Detail = combined.Length > DetailMaxLength ? combined[..DetailMaxLength] : combined;
    }
}
