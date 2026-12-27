namespace Noetrum.Persistence.SampleData;

/// <summary>
/// A clock loaders set to when something in the sample organisation happened, so tickets have a history to report on
/// instead of all starting when the data was loaded. It never runs ahead of the moment loading started.
/// </summary>
public sealed class SampleClock(DateTimeOffset latest) : TimeProvider
{
    private DateTimeOffset? _now;

    public override DateTimeOffset GetUtcNow() => _now ?? latest;

    public void MoveTo(DateTimeOffset at) => _now = at < latest ? at : latest;

    public void Advance(TimeSpan by) => MoveTo(GetUtcNow() + by);
}
