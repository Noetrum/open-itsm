namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// One firing episode of a monitoring alert, for the flap limit: which incident it opened, or, when the alert was
/// flapping, which incident it was noted on instead.
/// </summary>
/// <param name="AlertKey">The alert across its episodes, as stored (long or odd keys hashed like external ids).</param>
/// <param name="ExternalId">The episode's dedup key as an external id.</param>
public sealed class AlertEpisode(Guid id, string source, string alertKey, string externalId, Guid workItemId, bool suppressed, DateTimeOffset openedAt)
{
    public Guid Id { get; private init; } = id;

    public string Source { get; private init; } = source;

    public string AlertKey { get; private init; } = alertKey;

    public string ExternalId { get; private init; } = externalId;

    public Guid WorkItemId { get; private init; } = workItemId;

    /// <summary>The alert was flapping, so this episode opened nothing and was noted on <see cref="WorkItemId"/>.</summary>
    public bool Suppressed { get; private init; } = suppressed;

    public DateTimeOffset OpenedAt { get; private init; } = openedAt;
}
