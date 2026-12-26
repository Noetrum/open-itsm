namespace Noetrum.Modules.Sla.Contracts;

/// <summary>
/// Public event catalog for SLA timers. Payloads carry ids and timer facts, not record content. Each timer warns at
/// most once and breaches at most once.
/// </summary>
public static class SlaEvents
{
    /// <summary>A running timer has used the configured share of its target (<c>Sla:WarningPercent</c>).</summary>
    public const string Warning = "sla.warning";

    /// <summary>A timer passed its target before it was met.</summary>
    public const string Breached = "sla.breached";

    public static IReadOnlyList<string> All { get; } = [Warning, Breached];

    /// <param name="Id">The work item.</param>
    /// <param name="TimerId">The timer, unique per work item and kind.</param>
    /// <param name="Timer"><c>Response</c> or <c>Resolution</c>; more kinds may be added, so tolerate unknown values.</param>
    /// <param name="TypeKey">The work item's type.</param>
    /// <param name="PolicyKey">The SLA policy that started the timer.</param>
    /// <param name="DueAt">When the target is (or was) reached in business time.</param>
    public sealed record TimerPayload(Guid Id, Guid TimerId, string Timer, string TypeKey, string PolicyKey, DateTimeOffset DueAt);
}
