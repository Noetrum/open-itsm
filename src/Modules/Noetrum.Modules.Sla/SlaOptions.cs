namespace Noetrum.Modules.Sla;

public sealed class SlaOptions
{
    public const string SectionName = "Sla";

    /// <summary>Run the warning and breach worker in this process.</summary>
    public bool RunWorker { get; set; } = true;

    /// <summary>How often the worker looks for timers that reached their warning or target.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Work items checked per batch.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>A running timer warns once it has used this share of its target (1-99); 0 turns warnings off.</summary>
    public int WarningPercent { get; set; } = 75;

    /// <summary>
    /// Recorded events of items the module never saw created (such as items older than the module) are deleted after
    /// this.
    /// </summary>
    public TimeSpan OrphanEventRetention { get; set; } = TimeSpan.FromDays(7);

    internal double WarningFraction => WarningPercent / 100d;

    internal bool IsValid() =>
        PollInterval >= TimeSpan.FromSeconds(1) && PollInterval <= TimeSpan.FromMinutes(10)
        && BatchSize is >= 1 and <= 1000
        && WarningPercent is >= 0 and <= 99
        && OrphanEventRetention >= TimeSpan.FromDays(1);
}
