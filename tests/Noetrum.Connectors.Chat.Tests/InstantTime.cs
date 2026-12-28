namespace Noetrum.Connectors.Chat.Tests;

/// <summary>A clock where every wait is over at once, having moved the time on. Remembers the waits.</summary>
internal sealed class InstantTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public List<TimeSpan> Waits { get; } = [];

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        // HttpClient and token sources also make timers; only waits that are due count.
        if (dueTime > TimeSpan.Zero)
        {
            Waits.Add(dueTime);
            Now += dueTime;
        }

        return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}
