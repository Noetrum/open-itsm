namespace Noetrum.Persistence.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Run the dispatcher in this process. Turn off on instances that shouldn't dispatch.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    public int BatchSize { get; set; } = 50;

    /// <summary>After this many failed attempts a message is left as dead (unprocessed, with its last error) for an operator.</summary>
    public int MaxAttempts { get; set; } = 10;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromHours(1);

    internal bool IsValid() =>
        PollInterval > TimeSpan.Zero && BatchSize is > 0 and <= 1000 && MaxAttempts is > 0 and <= 100 &&
        RetryBaseDelay > TimeSpan.Zero && RetryMaxDelay >= RetryBaseDelay;
}
