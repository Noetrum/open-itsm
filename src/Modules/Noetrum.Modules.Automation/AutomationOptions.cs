namespace Noetrum.Modules.Automation;

public sealed class AutomationOptions
{
    public const string SectionName = "Automation";

    /// <summary>Turn automation off without deleting rules, e.g. while investigating a misbehaving rule.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// How many automation steps may follow one another: a rule reacting to a person's change is step 1, a rule
    /// reacting to that rule's change is step 2, and so on. Deeper chains are stopped and logged as skipped.
    /// </summary>
    public int MaxChainDepth { get; set; } = 3;

    /// <summary>Whether this process runs scheduled rules. Several instances may; each rule's turn is claimed by one.</summary>
    public bool RunScheduler { get; set; } = true;

    /// <summary>How often the scheduler looks for scheduled rules that are due.</summary>
    public TimeSpan SchedulerPollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The most work items one scheduled run acts on; the rest wait for its next turn.</summary>
    public int MaxScheduledItemsPerRun { get; set; } = 100;

    /// <summary>
    /// The most matching work items one scheduled run looks at, least recently changed first, when skipping those
    /// it has already acted on. The next run continues after the last one looked at, starting over past the end.
    /// </summary>
    public int MaxScheduledCandidates { get; set; } = 1000;

    internal bool IsValid() =>
        MaxChainDepth is >= 1 and <= 10
        && SchedulerPollInterval >= TimeSpan.FromSeconds(5) && SchedulerPollInterval <= TimeSpan.FromHours(1)
        && MaxScheduledItemsPerRun is >= 1 and <= 1000
        && MaxScheduledCandidates >= MaxScheduledItemsPerRun && MaxScheduledCandidates <= 10000;
}
