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

    internal bool IsValid() => MaxChainDepth is >= 1 and <= 10;
}
